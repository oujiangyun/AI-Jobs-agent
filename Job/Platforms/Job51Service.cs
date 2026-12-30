using System.Text.Json;
using System.Text.RegularExpressions;
using JobsManage.AI;
using JobsManage.Enums;
using JobsManage.Interfaces;
using JobsManage.Models;
using JobsManage.Services;
using JobsManage.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Net.Http;
using System.Windows.Controls;

namespace JobsManage.Platforms;

/// <summary>
/// 前程无忧自动化服务 - 重构版本
/// 继承BaseJobPlatformService，使用统一架构
/// </summary>
public class Job51Service : BaseJobPlatformService
{
    // 独立运行和 WPF CLI 使用同一平台浏览器能力。
    public static IJobPlatformBrowserOperations Browser { get; } =
        new SummaryBrowserOperations(() => new("51job.com", "https://login.51job.com/login.php?lang=c&url=https%3A%2F%2Fwww.51job.com%2F", "https://www.51job.com/", "Data/job51_cookie.json", SearchSelectors.LoadLoginIndicator(_Platform), "前程无忧"));

    private sealed class SummaryBrowserOperations(Func<PlatformBrowserSite> getSite) :
        PlatformBrowserOperations(getSite), IJobPlatformSummaryOperations, IJobPlatformApplicationOperations
    {
        // 同一搜索页面保留卡片的原始元数据，供审核和提交两次核对。
        private readonly Dictionary<string, string> _cardMetadata = new(StringComparer.Ordinal);
        private IPage? _searchPage;
        private string? _searchUrl;

        private async Task<ILocator?> LocateApplyButtonAsync(string jobUrl, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!PlaywrightUtil.IsReady || _searchPage is not { IsClosed: false } page
                || !ReferenceEquals(page, PlaywrightUtil.GetPageObject()) || page.Url != _searchUrl
                || !_cardMetadata.TryGetValue(jobUrl, out var metadata) || await IsVerificationPageAsync(page))
                return null;

            var config = SearchSelectors.Load(_Platform);
            var metadataConfig = config.GetProperty("cardMetadata");
            var value = await page.EvaluateAsync<string>("value => CSS.escape(value)", metadata);
            var exactMetadata = page.Locator($"{metadataConfig.GetProperty("selector").GetString()}[{metadataConfig.GetProperty("attribute").GetString()}={value}]");
            var card = page.Locator(config.GetProperty("resultItem").GetString()!).Filter(new() { Has = exactMetadata });
            if (await card.CountAsync() != 1)
                return null;

            var button = card.Locator(config.GetProperty("applyButton").GetString()!);
            return await button.CountAsync() == 1 && await button.IsVisibleAsync() && await button.IsEnabledAsync()
                && (await button.InnerTextAsync(new() { Timeout = 2000 })).Trim() == "投递" ? button : null;
        }

        public async Task<PlatformApplicationTarget?> PrepareApplicationAsync(string jobUrl, string cardText,
            CancellationToken cancellationToken = default)
        {
            if (await LocateApplyButtonAsync(jobUrl, cancellationToken) is null || _searchPage is not { } page)
                return null;

            return new(new Uri(page.Url).GetLeftPart(UriPartial.Path), await page.TitleAsync(), "投递", "job51_search_card");
        }

        public async Task<PlatformApplicationVerification> VerifyApplicationAsync(string jobUrl,
            PlatformApplicationTarget prepared, CancellationToken cancellationToken = default)
        {
            if (prepared.Surface != "job51_search_card" || prepared.ButtonText != "投递"
                || await LocateApplyButtonAsync(jobUrl, cancellationToken) is not { } button
                || _searchPage is not { } page || await page.TitleAsync() != prepared.PageTitle)
                return new("FORM_CHANGED");

            var search = SearchSelectors.Load(_Platform);
            var picker = search.GetProperty("attachmentPicker");
            var attachmentList = page.Locator(picker.GetProperty("list").GetString()!).Filter(new() { Visible = true });
            // 已经打开的弹窗无法关联到本次操作，请先人工处理。
            if (await attachmentList.CountAsync() > 0)
                return new("FORM_CHANGED");

            var receipt = page.Locator(search.GetProperty("applyReceipt").GetString()!).Filter(new() { Visible = true });
            if (await receipt.CountAsync() > 0)
                return new("RECEIPT_ALREADY_VISIBLE");

            return new(null, new ListApplicationAction(page, button, receipt, attachmentList, picker, prepared.PreferredAttachmentName, prepared.AuthorizeAttachmentSend));
        }

        private sealed class ListApplicationAction(IPage page, ILocator button, ILocator receipt,
            ILocator attachmentList, JsonElement picker, string? preferredName, Func<bool>? authorizeSend) : IVerifiedPlatformApplication
        {
            private async Task<ILocator?> SelectAttachmentAsync(string name)
            {
                var matchingName = page.Locator(picker.GetProperty("name").GetString()!)
                    .And(page.GetByText(name, new() { Exact = true }));
                var rows = attachmentList.Locator(picker.GetProperty("item").GetString()!);
                var row = rows.Filter(new() { Has = matchingName });
                var selectedSelector = picker.GetProperty("selectedRadio").GetString()!;
                var selectedRadios = rows.Locator(selectedSelector);
                var radio = row.Locator(picker.GetProperty("radio").GetString()!);

                // 必须能唯一确认目标附件；已经选中其他附件时停止。
                if (await row.CountAsync() != 1 || await radio.CountAsync() != 1 || !await radio.IsVisibleAsync())
                    return null;
                var selected = row.Locator(selectedSelector);
                if (await selectedRadios.CountAsync() == 0)
                {
                    await radio.ClickAsync(new() { Timeout = 2000 });
                    await selected.WaitForAsync(new() { Timeout = 2000 });
                }
                return await selected.CountAsync() == 1 && await selectedRadios.CountAsync() == 1 ? selected : null;
            }

            private async Task<bool> TrySendAttachmentAsync(ILocator selected, Func<bool> authorize)
            {
                var container = attachmentList.Locator(picker.GetProperty("sendContainer").GetString()!);
                var send = container.Locator(picker.GetProperty("sendButton").GetString()!)
                    .Filter(new() { Visible = true });
                // 按钮必须与附件同属一个弹窗，且发送前仍是同一个选中的附件。
                if (await send.CountAsync() != 1 || !await send.IsEnabledAsync()
                    || await selected.CountAsync() != 1
                    || await attachmentList.Locator(picker.GetProperty("selectedRadio").GetString()!).CountAsync() != 1
                    || await receipt.CountAsync() != 0 || !authorize())
                    return false;

                try { await send.ClickAsync(new() { Timeout = 3000 }); }
                catch (TimeoutException) { /* 发送可能已生效，继续读取回执。 */ }
                catch (PlaywrightException) { /* 发送可能已生效，继续读取回执。 */ }
                return true;
            }

            public async Task<string?> SubmitOnceAsync()
            {
                var previousPages = page.Context.Pages.ToHashSet();
                // 仅点击一次。超时也可能已经送出，只继续核对本次操作产生的回执。
                try { await button.ClickAsync(new() { Timeout = 4000 }); }
                catch (PlaywrightException) { }
                catch (TimeoutException) { }

                // 给用户留出在 51job 弹窗中选择附件并发送的时间。
                var deadline = DateTime.UtcNow.AddSeconds(authorizeSend is null ? 120 : 15);
                var sendAttempted = authorizeSend is null;
                var selectionPending = !string.IsNullOrEmpty(preferredName);
                while (!page.IsClosed && DateTime.UtcNow < deadline)
                {
                    if (selectionPending && await attachmentList.CountAsync() == 1)
                    {
                        selectionPending = false;
                        ILocator? selected = null;
                        try { selected = await SelectAttachmentAsync(preferredName!); }
                        catch (TimeoutException) { /* 无法确认附件时保留弹窗供核对。 */ }
                        catch (PlaywrightException) { /* 无法确认附件时保留弹窗供核对。 */ }
                        if (authorizeSend != null)
                        {
                            if (selected is null || !await TrySendAttachmentAsync(selected, authorizeSend))
                                return null;
                            sendAttempted = true;
                            deadline = DateTime.UtcNow.AddSeconds(15);
                        }
                    }

                    if (!sendAttempted)
                    {
                        await Task.Delay(250);
                        continue;
                    }

                    // 仅接收本次点击后出现的可见成功弹窗。
                    if (!page.IsClosed && await receipt.CountAsync() == 1)
                    {
                        try
                        {
                            var text = (await receipt.InnerTextAsync(new() { Timeout = 1000 })).Trim();
                            if (text.Contains("投递成功", StringComparison.Ordinal))
                                return text;
                        }
                        catch (TimeoutException) { /* 弹窗可能已消失，继续核对成功页。 */ }
                        catch (PlaywrightException) { /* 页面可能已导航，继续核对成功页。 */ }
                    }

                    if (page.Context.Pages.Any(candidate => !candidate.IsClosed
                        && (candidate == page || !previousPages.Contains(candidate))
                        && IsApplySuccessPage(candidate.Url)))
                        return "51job 投递成功（平台成功页）";

                    await Task.Delay(250);
                }
                return null;
            }
        }

        public async Task<PlatformJobSummaries> SearchSummariesAsync(string keyword, string city, int limit,
            CancellationToken cancellationToken)
        {
            var cityCode = Job51Enums.GetCityCodeByName(city);
            if (string.IsNullOrEmpty(cityCode))
                return new([], "UNSUPPORTED_CITY");

            await PlaywrightUtil.InitAsync().WaitAsync(cancellationToken);
            var page = PlaywrightUtil.GetPageObject();
            var config = SearchSelectors.Load(_Platform);
            var url = $"https://we.51job.com/pc/search?jobArea={Uri.EscapeDataString(cityCode)}&keyword={Uri.EscapeDataString(keyword)}";
            _cardMetadata.Clear();
            _searchPage = null;
            _searchUrl = null;
            await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15000 })
                .WaitAsync(cancellationToken);

            var cards = page.Locator(config.GetProperty("resultItem").GetString()!);
            try
            {
                await cards.First.WaitForAsync(new() { Timeout = 8000 }).WaitAsync(cancellationToken);
            }
            catch (TimeoutException)
            {
                // 列表未出现时明确返回原因，避免把验证页当成零结果。
                var code = await IsVerificationPageAsync(page) ? "VERIFICATION_REQUIRED" : "SEARCH_LIST_UNAVAILABLE";
                return new([], code);
            }

            var results = new List<PlatformJobSummary>();
            var count = Math.Min(await cards.CountAsync(), limit);
            for (var index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (job, candidateUrl, id) = await ReadSearchCardAsync(cards.Nth(index), config).WaitAsync(cancellationToken);
                if (candidateUrl.Length > 0)
                {
                    var metadata = config.GetProperty("cardMetadata");
                    var raw = await cards.Nth(index).Locator(metadata.GetProperty("selector").GetString()!).First
                        .GetAttributeAsync(metadata.GetProperty("attribute").GetString()!, new() { Timeout = 2000 });
                    // 列表重新渲染时不把另一张卡片登记到该岗位。
                    if (raw != null && TryReadJobId(raw, metadata) == id)
                        _cardMetadata.TryAdd(candidateUrl, raw);
                }
                if (job.JobName.Length > 0)
                    results.Add(new(id, job.JobName, job.CompanyName, job.Salary, job.JobArea, job.CompanyTag,
                        candidateUrl.Length > 0 ? candidateUrl : null));
            }
            _searchPage = page;
            _searchUrl = page.Url;
            return new(results);
        }
    }

    public override IJobPlatformBrowserOperations BrowserOperations => Browser;

    private readonly Job51Config _job51Config;
    private readonly AppConfig _appConfig;
    private int _maxPage = 50;
    private int _currentPage = 1;
    private readonly Action<string>? _uiLogAction;
    private const string _Platform = "job51";
    // 每次开始一项操作时读取配置，更新输出目录中的 JSON 后即可生效。
    private static string Selector(string section, string key) =>
        SearchSelectors.LoadSection(_Platform, section).GetProperty(key).GetString()!;

    private sealed class VerificationRequiredException() :
        Exception("前程无忧需要人工完成访问验证。请点击「显示浏览器」，完成滑动验证后再试。");

    private IPage? _verificationPage;
    private (IPage Page, string Title, string Company, string CandidateUrl)? _pendingDetail;

    private static async Task<bool> IsVerificationPageAsync(IPage page)
    {
        var config = SearchSelectors.LoadSection(_Platform, "verification");
        return (await page.TitleAsync()).Contains(config.GetProperty("pageTitle").GetString()!, StringComparison.Ordinal)
            || await page.Locator(config.GetProperty("indicator").GetString()!).First.IsVisibleAsync();
    }

    private async Task CheckVerificationAsync(IPage page)
    {
        if (await IsVerificationPageAsync(page))
        {
            // 保留验证标签页，下次操作先检查这一页，避免刷新滑块。
            _verificationPage = page;
            await page.BringToFrontAsync();
            LogWarningToUI("前程无忧需要人工完成访问验证。请点击「显示浏览器」，完成滑动验证后再试。");
            throw new VerificationRequiredException();
        }

        if (ReferenceEquals(_verificationPage, page))
            _verificationPage = null;
    }

    private async Task CheckPendingVerificationAsync()
    {
        if (_verificationPage is { IsClosed: false } page)
            await CheckVerificationAsync(page);
        else
            _verificationPage = null;
    }

    private static bool IsApplySuccessPage(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && PlatformBrowserOperations.IsHost("51job.com", uri.Host)
        && uri.AbsolutePath.Contains("applysuccess", StringComparison.OrdinalIgnoreCase);

    private static string? TryReadJobId(string raw, JsonElement metadata)
    {
        try
        {
            using var document = JsonDocument.Parse(raw);
            var field = metadata.GetProperty("fields").GetProperty("externalJobId").GetString()!;
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty(field, out var value) ? value.ToString() : null;
        }
        catch (JsonException) { return null; }
    }

    // sensorsdata 位于卡片内部，不同卡片的标题和公司必须从同一个节点读取。
    private static async Task<(Job Job, string CandidateUrl, string ExternalJobId)> ReadSearchCardAsync(ILocator card, JsonElement config)
    {
        var metadataConfig = config.GetProperty("cardMetadata");
        var metadataNode = card.Locator(metadataConfig.GetProperty("selector").GetString()!).First;
        JsonElement metadata = default;
        if (await metadataNode.CountAsync() > 0)
        {
            var value = await metadataNode.GetAttributeAsync(metadataConfig.GetProperty("attribute").GetString()!);
            try
            {
                using var document = JsonDocument.Parse(value ?? "{}");
                metadata = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                // 埋点数据缺失或格式变化时，保留卡片上仍可读的字段。
            }
        }

        string ReadMetadata(string key)
        {
            var field = metadataConfig.GetProperty("fields").GetProperty(key).GetString()!;
            return metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty(field, out var item)
                ? item.ToString().Trim()
                : "";
        }

        async Task<string> ReadFieldAsync(string key)
        {
            var selectors = config.GetProperty("fields").GetProperty(key).EnumerateArray();
            foreach (var selector in selectors)
            {
                var element = card.Locator(selector.GetString()!).First;
                if (await element.CountAsync() > 0 && (await element.InnerTextAsync()).Trim() is { Length: > 0 } text)
                    return text;
            }
            return "";
        }

        var job = new Job
        {
            JobName = await ReadFieldAsync("title"),
            CompanyName = await ReadFieldAsync("company"),
            Salary = await ReadFieldAsync("salary"),
            JobArea = await ReadFieldAsync("location"),
            Recruiter = "前程无忧"
        };
        job.JobName = job.JobName.Length > 0 ? job.JobName : ReadMetadata("title");
        job.Salary = job.Salary.Length > 0 ? job.Salary : ReadMetadata("salary");
        job.JobArea = job.JobArea.Length > 0 ? job.JobArea : ReadMetadata("location");
        var tags = config.GetProperty("fields").GetProperty("tags")[0].GetString()!;
        job.CompanyTag = string.Join(" / ", (await card.Locator(tags).AllInnerTextsAsync())
            .Append(ReadMetadata("experience")).Append(ReadMetadata("education"))
            .Select(tag => tag.Trim()).Where(tag => tag.Length > 0).Distinct());

        var area = Regex.Replace(job.JobArea, @"[\s·・.／/\-]+", "");
        var jobId = ReadMetadata("externalJobId");
        var templates = SearchSelectors.LoadSection(_Platform, "detail").GetProperty("urlTemplates");
        // 只为配置中有已知路径的地区生成候选链接，详情核验之前不写入 Href。
        var candidate = templates.EnumerateObject().FirstOrDefault(template =>
            template.Name.Replace("·", "") == area || template.Name.Replace("·", "") == area + "区");
        var candidateUrl = candidate.Value.ValueKind == JsonValueKind.String
            && Regex.IsMatch(jobId, @"\A[0-9]+\z")
            ? candidate.Value.GetString()!.Replace("{jobId}", jobId, StringComparison.Ordinal)
            : "";
        return (job, candidateUrl, jobId);
    }

    public Job51Service(
        HttpClient httpClient,
        ILogger<Job51Service> logger,
        CSharpAIService aiService,
        AppConfig config,
        Action<string> uiLogAction,
        DataManager? dataManager = null,
        RetryService? retryService = null) : base(httpClient, logger, aiService, uiLogAction, dataManager, retryService)
    {
        _job51Config = config.Job51;
        _appConfig = config;
        _uiLogAction = uiLogAction;
    }

    // 实现抽象属性
    public override string PlatformName => "前程无忧";
    protected override string LoginUrl => "https://login.51job.com/login.php?lang=c&url=https://www.51job.com/&qrlogin=2";
    protected override string BaseSearchUrl => "https://we.51job.com/pc/search?";
    protected override string DataFileName => "job51_data.json";
    protected override string CookieFileName => "job51_cookie.json";

    // 实现抽象方法
    public override async Task<bool> IsLoginRequiredAsync()
    {
        try
        {
            var page = await GetValidPageAsync();
        if (page == null)
        {
            LogErrorToUI("无法获取有效页面，尝试重新初始化浏览器");
            await ReinitializeBrowserAsync();
            page = PlaywrightUtil.GetPageObject();
        }
            var loginElement = page.Locator(Selector("login", "statusContainer"));
            if (await loginElement.CountAsync() > 0)
            {
                var text = await loginElement.First.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 });
                return text != null && text.Contains("登录");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "检查登录状态时发生异常");
        }
        return false;
    }

    protected override async Task ScanLoginAsync(CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogInformation("等待扫码登陆..");
            var page = await GetValidPageAsync();
        if (page == null)
        {
            LogErrorToUI("无法获取有效页面，尝试重新初始化浏览器");
            await ReinitializeBrowserAsync();
            page = PlaywrightUtil.GetPageObject();
        }
            await page.GotoAsync(LoginUrl).WaitAsync(cancellationToken);
            await page.WaitForSelectorAsync(SearchSelectors.LoadLoginIndicator(_Platform)).WaitAsync(cancellationToken);
            await PlaywrightUtil.SaveCookies(GetCookieFilePath());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "扫码登录异常");
            throw;
        }
    }

    protected override SearchCriteria GetSearchCriteria()
    {
        return CreateSearchCriteria(
            _job51Config.Keywords,
            new List<string> { _job51Config.JobArea },
            string.Join(",", _job51Config.Salary),
            _appConfig.AI?.BaseUrl != null && !string.IsNullOrEmpty(_appConfig.AI.ApiKey),
            "您好，我对这个职位很感兴趣，希望能有机会进一步沟通。"
        );
    }

    protected override void DisplayConfigInfo()
    {
        LogWarningToUI("=== 前程无忧配置信息 ===");
        LogWarningToUI($"关键词: {string.Join(", ", _job51Config.Keywords)}");
        LogWarningToUI($"工作地区: {_job51Config.JobArea}");
        LogWarningToUI($"薪资范围: {string.Join(", ", _job51Config.Salary)}");
        LogWarningToUI("=================");
    }

    protected override async Task<List<Job>> DoWork(SearchCriteria criteria, CancellationToken cancellationToken) {
        await CheckPendingVerificationAsync();
        List<Job> resultJobs = new List<Job>();
        for (int pageNum = 1; pageNum <= _maxPage; pageNum++)
        {

          

            cancellationToken.ThrowIfCancellationRequested();
            var jobListLocator = await SearchJobListAsync(criteria, pageNum, cancellationToken);
            if (jobListLocator == null)
            {
                _logger.LogWarning("未找到职位列表");
               
                return resultJobs;
            }
            _logger.LogInformation("找到 {Count} 个职位卡片", jobListLocator.CountAsync());
            // 4. 解析并投递职位
            _logger.LogInformation("开始解析和投递职位...");
            var jobs = await ParseAndApplyJobsAsync(jobListLocator, criteria, cancellationToken);
            // 设置结果
           

            resultJobs.AddRange(jobs);
           
            if (resultJobs.Count >= criteria.MaxApplyCount)
            {//达到最大投递数，停止

                LogWarningToUI("达到最大投递数，停止运行");
                break;
            }
        }

        return resultJobs;

    }

    private async Task<ILocator?> SearchJobListAsync(SearchCriteria criteria, int pageNum, CancellationToken cancellationToken)
    {
        var page = await GetValidPageAsync();
        if (page == null)
        {
            LogErrorToUI("无法获取有效页面，尝试重新初始化浏览器");
            await ReinitializeBrowserAsync();
            page = PlaywrightUtil.GetPageObject();
        }

        try
        {
            // 构建搜索URL
          ;
          var searchUrl = BuildSearchUrl(criteria, pageNum);


        



          //  LogToUI($"前程无忧搜索URL: {searchUrl}");

            // 添加页面状态检查和重试机制
            try
            {
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000, // 30秒超时
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            }
            catch (Exception ex) when (ex.Message.Contains("Target closed") || ex.Message.Contains("TargetClosedException"))
            {
                LogErrorToUI($"页面已关闭，尝试重新初始化: {ex.Message}");
                await ReinitializeBrowserAsync();
                page = PlaywrightUtil.GetPageObject();
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000,
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            }
            catch (TimeoutException ex)
            {
                LogErrorToUI($"页面导航超时，重试一次: {ex.Message}");
                await CheckVerificationAsync(page);
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000,
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            }
            await CheckVerificationAsync(page);
            if (pageNum > 1)
                await NavigateToPage(page, pageNum, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded).WaitAsync(cancellationToken);//页面加载完成

            //选择最新 
            if (pageNum == 1)
            {
                //在第一次搜索时选择最新排序
                var latestSort = page.Locator(Selector("search", "latestSort"));
                await latestSort.ClickAsync();
            }
          


            try
            {
                var locator = page.Locator(SearchSelectors.Load(_Platform).GetProperty("resultItem").GetString()!);
                if (await locator.CountAsync() > 0)
                {
                    int count = await locator.CountAsync();

                    return locator;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug("失败: {Error}", ex.Message);
            }


            LogWarningToUI("未找到前程无忧职位列表容器");
            return null;
        }
        catch (Exception ex) when (ex.Message.Contains("Target closed") || ex.Message.Contains("TargetClosedException"))
        {
            LogErrorToUI($"页面已关闭: {ex.Message}");
            await ReinitializeBrowserAsync();
            return null;
        }
        catch (TimeoutException ex)
        {
            LogErrorToUI($"页面导航超时: {ex.Message}");
            return null;
        }
        catch (Exception ex) when (ex is not VerificationRequiredException)
        {
            LogErrorToUI($"前程无忧搜索职位列表失败: {ex.Message}");
            return null;
        }
    }

    private async Task<List<Job>> ParseAndApplyJobsAsync(ILocator jobListLocator, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var appliedJobs = new List<Job>();

        try
        {



            var page = await GetValidPageAsync();
        if (page == null)
        {
            LogErrorToUI("无法获取有效页面，尝试重新初始化浏览器");
            await ReinitializeBrowserAsync();
            page = PlaywrightUtil.GetPageObject();
        }



            for (int i = 0; i < jobListLocator.CountAsync().Result; i++) // 限制处理数量
            {
                if (cancellationToken.IsCancellationRequested) break;


                var searchConfig = SearchSelectors.Load(_Platform);
                var card = jobListLocator.Nth(i);
                var (summary, candidateUrl, _) = await ReadSearchCardAsync(card, searchConfig);
                if (string.IsNullOrWhiteSpace(summary.JobName))
                    continue;

                // 已知地区使用岗位 ID 拼接详情地址，其余地区由网站自身的点击打开详情。
                IPage detailPage;
                var hasCandidate = Uri.TryCreate(candidateUrl, UriKind.Absolute, out var candidate)
                    && candidate.Scheme == Uri.UriSchemeHttps && candidate.Host == "jobs.51job.com";
                if (_pendingDetail is { } pending && !pending.Page.IsClosed
                    && pending.Title == summary.JobName && pending.Company == summary.CompanyName
                    && pending.CandidateUrl == candidateUrl)
                {
                    // 手动验证后重新运行时，使用已打开的详情页，避免再次请求相同地址。
                    detailPage = pending.Page;
                    _pendingDetail = null;
                }
                else if (hasCandidate)
                {
                    detailPage = await page.Context.NewPageAsync();
                    await detailPage.GotoAsync(candidate!.AbsoluteUri,
                        new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(cancellationToken);
                }
                else
                {
                    var titleSelector = searchConfig.GetProperty("fields").GetProperty("title")[0].GetString()!;
                    detailPage = await page.RunAndWaitForPopupAsync(
                        () => card.Locator(titleSelector).First.ClickAsync()).WaitAsync(cancellationToken);
                }

                try
                {
                    await detailPage.WaitForLoadStateAsync(LoadState.DOMContentLoaded).WaitAsync(cancellationToken);
                    Job? job;
                    try
                    {
                        await CheckVerificationAsync(detailPage);
                        job = await GetJobDetailInfo(detailPage);
                        // 详情读不到时复查，区分延迟出现的验证页与普通解析失败。
                        if (job is null || string.IsNullOrWhiteSpace(job.JobInfo))
                        {
                            await CheckVerificationAsync(detailPage);
                            job = null;
                        }
                    }
                    catch (VerificationRequiredException)
                    {
                        _pendingDetail = (detailPage, summary.JobName, summary.CompanyName, candidateUrl);
                        throw;
                    }

                    // 核对实际详情标题和候选路径，避免把跳转后的其他职位当作原职位。
                    if (job is not null &&
                        (!string.Equals(job.JobName.Trim(), summary.JobName, StringComparison.Ordinal)
                         || !Uri.TryCreate(detailPage.Url, UriKind.Absolute, out var actual)
                         || actual.Scheme != Uri.UriSchemeHttps || actual.Host != "jobs.51job.com"
                         || (hasCandidate && actual.AbsolutePath != candidate!.AbsolutePath)))
                    {
                        job = null;
                    }

                    if (job is not null)
                        job.Href = detailPage.Url;

                    if (job == null)
                    {
                        LogWarningToUI($"前程无忧第 {i + 1} 个职位卡片解析结果为空");
                        await detailPage.CloseAsync();
                        continue;
                    }

                    LogToUI($"前程无忧成功解析职位 {i + 1}: {job.JobName} - {job.CompanyName}");

                    // 检查黑名单
                    if (IsJobInBlacklist(job).Result)
                    {
                        LogToUI($"跳过黑名单职位: {job.CompanyName} - {job.JobName}");
                        await detailPage.CloseAsync();
                        continue;
                    }

                    // 检查是否已投递
                    if (IsJobAlreadyApplied(job).Result)
                    {
                        LogToUI($"跳过已投递职位: {job.CompanyName} - {job.JobName}");
                        await detailPage.CloseAsync();
                        continue;
                    }
                    if (IsJobViewedByNameAsync(job).Result)
                    {
                        LogToUI($"跳过浏览过并不合适的岗位: {job.CompanyName} - {job.JobName}");
                        await detailPage.CloseAsync();
                        continue;

                    }




                    if (IsFilteredByKeywords(job))
                    {

                        LogToUI($"岗位包含过滤词，跳过: {job.CompanyName} - {job.JobName}");
                        await detailPage.CloseAsync();
                        continue;
                    }
                    // 投递职位
                    var applyResult = await ApplyJobAsync(detailPage, criteria, job, cancellationToken);
                    StopBatchIfRequired(applyResult);
                    if (applyResult.Success)
                    {
                        await MarkJobAsAppliedAsync(job);
                        appliedJobs.Add(job);
                        _logger.LogInformation("成功投递: {Company} - {Job}", job.CompanyName, job.JobName);
                        LogToUI($"成功投递: {job.CompanyName} - {job.JobName}");
                        await detailPage.CloseAsync();
                    }
                    else
                    {


                        LogErrorToUI($"投递失败: {job.CompanyName} - {job.JobName}, 原因: {applyResult.Message}");
                        _logger.LogWarning("投递失败: {Company} - {Job}, 原因: {Reason}",

                            job.CompanyName, job.JobName, applyResult.Message);
                    }

                    // 投递间隔

                    // 投递间隔
                    await SafeDelayAsync(2, cancellationToken); // 默认2秒间隔


                    await detailPage.CloseAsync();

                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not (JobMatchStoppedException or SubmissionUncertainException or VerificationRequiredException))
                {
                    _logger.LogWarning(ex, "前程无忧解析第 {Index} 个职位卡片失败", i + 1);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (JobMatchStoppedException or SubmissionUncertainException or VerificationRequiredException))
        {
            _logger.LogError(ex, "前程无忧解析和投递过程中发生错误");
        }

        return appliedJobs;
    }

    /// <summary>
    /// 解析前程无忧职位卡片
    /// </summary>
    private async Task<Job?> GetJobDetailInfo(IPage detailPage)
    {
        try
        {
            var fields = SearchSelectors.LoadSection(_Platform, "detail").GetProperty("fields");
            var job = new Job();

            // 职位名称
            job.JobName = await detailPage.Locator(fields.GetProperty("title").GetString()!).First.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 });


            // 公司名称
            job.CompanyName = await detailPage.Locator(fields.GetProperty("company").GetString()!).First.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 });

            //薪资
            job.Salary = await detailPage.Locator(fields.GetProperty("salary").GetString()!).First.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 });

            //岗位信息
            job.JobInfo = await detailPage.Locator(fields.GetProperty("description").GetString()!).First.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 });





            // 设置其他信息
            job.JobArea = _job51Config.JobArea;
            job.Recruiter = "前程无忧";

            // 验证必要字段
            if (string.IsNullOrEmpty(job.JobName) && string.IsNullOrEmpty(job.CompanyName))
            {
                _logger.LogWarning("前程无忧职位信息完全为空，跳过此卡片");
                return null;
            }

            return job;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "解析前程无忧职位卡片失败");
            return null;
        }
    }



    public override async Task<List<Job>> SearchJobsAsync(SearchCriteria criteria)
    {
        var jobs = new List<Job>();
        await CheckPendingVerificationAsync();

        try
        {
            var page = await GetValidPageAsync();
        if (page == null)
        {
            LogErrorToUI("无法获取有效页面，尝试重新初始化浏览器");
            await ReinitializeBrowserAsync();
            page = PlaywrightUtil.GetPageObject();
        }

            foreach (var keyword in criteria.Keywords)
            {
                var searchUrl = GetSearchUrl() + "&keyword=" + Uri.EscapeDataString(keyword);
                // 添加页面状态检查和重试机制
            try
            {
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000, // 30秒超时
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            }
            catch (Exception ex) when (ex.Message.Contains("Target closed") || ex.Message.Contains("TargetClosedException"))
            {
                LogErrorToUI($"页面已关闭，尝试重新初始化: {ex.Message}");
                await ReinitializeBrowserAsync();
                page = PlaywrightUtil.GetPageObject();
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000,
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            }
            catch (TimeoutException ex)
            {
                LogErrorToUI($"页面导航超时，重试一次: {ex.Message}");
                await CheckVerificationAsync(page);
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000,
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });
            }
                await CheckVerificationAsync(page);
                var selectors = SearchSelectors.Load(_Platform);
                var cards = page.Locator(selectors.GetProperty("resultItem").GetString()!);
                await cards.First.WaitForAsync(new LocatorWaitForOptions { Timeout = 10000 });
                var count = Math.Min(await cards.CountAsync(), 10);
                for (var index = 0; index < count; index++)
                {
                    var (job, _, _) = await ReadSearchCardAsync(cards.Nth(index), selectors);
                    if (!string.IsNullOrWhiteSpace(job.JobName))
                        jobs.Add(job);
                }
            }
        }
        catch (Exception ex) when (ex is not VerificationRequiredException)
        {
            _logger.LogError(ex, "搜索职位时发生异常");
        }

        return jobs;
    }

    /// <summary>
    /// 投递前程无忧职位
    /// </summary>
    /// <param name="detailPage"></param>
    /// <param name="criteria"></param>
    /// <param name="job"></param>
    /// <returns></returns>
    public async Task<ApplyResult> ApplyJobAsync(IPage detailPage, SearchCriteria criteria, Job job, CancellationToken cancellationToken = default)
    {
        // 点击和读取回执只执行一次。
        return await ExecuteApplyOnceAsync(
            async () => await ApplyJobInternalAsync(detailPage, criteria, job, cancellationToken),
            "投递职位", cancellationToken: cancellationToken);
    }

    /// <summary>
    /// 投递前程无忧职位的内部实现
    /// </summary>
    /// <param name="detailPage"></param>
    /// <param name="criteria"></param>
    /// <param name="job"></param>
    /// <returns></returns>

    private async Task<ApplyResult> ApplyJobInternalAsync(IPage detailPage, SearchCriteria criteria, Job job, CancellationToken cancellationToken)
    {
        var result = new ApplyResult { Success = false };

        var clickStarted = false;
        try
        {
            //判断是否符合AI筛选
            if (criteria.EnableAI)
            {
                string filter = string.Join(",", _appConfig.FilterKeywords);
                string keywords = string.Join(" ", criteria.Keywords);
                var aiResult = await EvaluateJobAsync(job, keywords, "", filter, cancellationToken);
                if (aiResult.Status != JobMatchStatus.Matched)
                {

                    try
                    {
                        await detailPage.CloseAsync();
                    }
                    catch (PlaywrightException ex)
                    {
                        _logger.LogWarning(ex, "关闭岗位详情页失败");
                    }
                    return new ApplyResult { JobMatch = aiResult, Message = aiResult.Reason };
                }
            }


            var button = detailPage.Locator(Selector("detail", "applyButton")).Locator("visible=true");
            if (await button.CountAsync() != 1 || !await button.IsEnabledAsync())
                return ApplyResult.CreateFailure("未找到唯一可用的投递按钮");

            var previousPages = detailPage.Context.Pages.ToHashSet();
            cancellationToken.ThrowIfCancellationRequested();
            clickStarted = true;
            try { await button.ClickAsync(); }
            catch (PlaywrightException) { /* 点击可能已生效，继续核对结果页。 */ }
            catch (TimeoutException) { /* 点击可能已生效，继续核对结果页。 */ }

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                // 只检查本次提交页与新开的标签页，避免误用之前的成功页。
                var confirmed = detailPage.Context.Pages.FirstOrDefault(page => !page.IsClosed &&
                    (page == detailPage || !previousPages.Contains(page)) &&
                    IsApplySuccessPage(page.Url));
                if (confirmed != null)
                {
                    if (confirmed != detailPage)
                    {
                        try { await confirmed.CloseAsync(); }
                        catch (PlaywrightException) { /* 关闭标签页不影响已经确认的结果。 */ }
                    }
                    return ApplyResult.CreateSuccess("投递成功");
                }
                await Task.Delay(250);
            }
            result.Message = "51job 投递结果待核实，未读取到成功页。";
            result.RequiresVerification = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            result.Message = $"投递异常: {ex.Message}";
            result.RequiresVerification = clickStarted;
            _logger.LogError(ex, "投递职位时发生异常");
        }


        return result;
    }

    // 私有辅助方法
    private string BuildSearchUrl(SearchCriteria criteria, int pageNum)
    {
        var keyword = criteria.Keywords.FirstOrDefault() ?? "";
        return BaseSearchUrl +
               AppendParam("jobArea", Job51Enums.GetCityCodeByName(_job51Config.JobArea)) +
               AppendListParam("salary", _job51Config.Salary) +
               "&keyword=" + Uri.EscapeDataString(keyword) +
               "&pageNum=" + pageNum;
    }

    private string GetSearchUrl()
    {
        return BaseSearchUrl +
           AppendParam("jobArea", Job51Enums.GetCityCodeByName(_job51Config.JobArea)) +
            AppendListParam("salary", _job51Config.Salary);
    }

    private string AppendParam(string key, string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return "&" + key + "=" + Uri.EscapeDataString(value);
    }

    private string AppendListParam(string key, List<string> values)
    {
        if (values == null || values.Count == 0) return "";
        return "&" + key + "=" + string.Join(",", values.Select(Uri.EscapeDataString));
    }


    /// <summary>
    /// 模拟跳转到指定页码
    /// </summary>
    /// <param name="page"></param>
    /// <param name="pageNum"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    private async Task NavigateToPage(IPage page, int pageNum, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await CheckVerificationAsync(page);
            try
            {
                var pageInput = page.Locator(SearchSelectors.Load(_Platform).GetProperty("pagination").GetProperty("input").GetString()!);
                await pageInput.ClickAsync();
                await SafeDelayAsync(5, cancellationToken);
                await pageInput.ClearAsync();
                await pageInput.FillAsync(pageNum.ToString());

                var jumpButton = page.Locator(SearchSelectors.Load(_Platform).GetProperty("pagination").GetProperty("jumpButton").GetString()!);
                await jumpButton.ClickAsync();

                // 滚动到顶部
                await page.EvaluateAsync("window.scrollTo(0, 0);");
                _logger.LogInformation("第 {PageNum} 页", pageNum);
                break;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogError(e, "页面跳转异常...");
                await SafeDelayAsync(1, cancellationToken);
                await CheckVerificationAsync(page);
                await page.ReloadAsync();
            }
        }
    }

  

    /// <summary>
    /// 重新初始化浏览器
    /// </summary>
    private async Task ReinitializeBrowserAsync()
    {
        try
        {
            LogToUI("正在重新初始化浏览器...");
            PlaywrightUtil.Close();
            await Task.Delay(2000); // 等待资源释放
            await InitializeBrowserAsync();
            LogToUI("浏览器重新初始化完成");
        }
        catch (Exception ex)
        {
            LogErrorToUI($"重新初始化浏览器失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 获取有效页面，如果页面无效则重新初始化
    /// </summary>
    private async Task<IPage?> GetValidPageAsync()
    {
        try
        {
            var page = PlaywrightUtil.GetPageObject();
            if (await IsPageValidAsync(page))
            {
                return page;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "检查页面有效性时发生异常");
        }
        return null;
    }

    /// <summary>
    /// 检查页面是否仍然有效
    /// </summary>
    private async Task<bool> IsPageValidAsync(IPage page)
    {
        try
        {
            // 检查页面是否已关闭
            if (page.IsClosed)
            {
                return false;
            }

            // 尝试获取页面URL来验证页面状态
            var url = page.Url;
            return !string.IsNullOrEmpty(url);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
