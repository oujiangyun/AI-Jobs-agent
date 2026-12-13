using JobsManage.AI;
using JobsManage.Enums;
using JobsManage.Interfaces;
using JobsManage.Models;
using JobsManage.Services;
using JobsManage.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Input;

namespace JobsManage.Platforms;

/// <summary>
/// 智联招聘自动化服务 - 重构版本
/// 继承BaseJobPlatformService，使用统一架构
/// </summary>
public class ZhilianService : BaseJobPlatformService
{
    // 独立运行和 WPF CLI 使用同一平台浏览器能力。
    public static IJobPlatformBrowserOperations Browser { get; } =
        new ZhilianBrowserOperations();

    public override IJobPlatformBrowserOperations BrowserOperations => Browser;

    private readonly ZhilianConfig _zhilianConfig;
    private readonly AppConfig _appConfig;
    private int _maxPage = 500;
    private readonly Action<string>? _uiLogAction;
    private const string _Platform = "智联招聘";

    // 页面元素选择器
    private static class Locators
    {
        //// 登录相关 
        public const string LoginBtn = "div.zppp-panel-normal-bar__img";

        //// 搜索页面相关
        //public const string AllSelectCheckbox = "i.betch__checkall__checkbox";
        //public const string SubmitBtn = "button.collect-and-apply__btn";
        //public const string DescSubmitBtn = "button.a-button.a--bordered.a--filled";
        //public const string PageInput = "input.soupager__pagebox__goinp";



       


        // 职位详情页相关
        public const string JobDetail = "div.job-description__content, div.describtion__detail-content";
        public const string JobTitle = ".job-detail-summary__title-text, .job-detail-summary__title, h1.summary-plane__title, h3.summary-plane__title";
        public const string CompanyName = "a.job-detail-summary__company-name, a.company__title";
        public const string JobSalary = ".job-detail-summary__salary, span.summary-plane__salary";
        public const string JobLocation = ".job-detail-summary__tag span, ul.summary-plane__info li";
        public const string JobExperience = "span.job-experience";
        public const string JobEducation = "span.job-education";
        public const string ApplyButton = "button.a-button.job-detail-summary__apply, button:has-text('立即投递')";
        public const string JobDescription = ".job-description__content, div.describtion__detail-content";




        public const string DeliverySuccessModal = "div.deliver-greeting-modal__box";
        public const string DeliverySuccessCloseButton = "button.deliver-greeting-modal__close";
        public const string ApplyLimit = "div.apply-limit"; // 投递限制提示

    }

    public ZhilianService(
        HttpClient httpClient,
        ILogger<ZhilianService> logger,
        CSharpAIService aiService,
        AppConfig config,
        DataManager? dataManager = null,
        Action<string>? uiLogAction = null,
        RetryService? retryService = null) : base(httpClient, logger, aiService, uiLogAction, dataManager, retryService)
    {
        _zhilianConfig = config.Zhilian;
        _appConfig = config;
        _uiLogAction = uiLogAction;
    }

    // 实现抽象属性
    public override string PlatformName => "智联招聘";
    protected override string LoginUrl => "https://passport.zhaopin.com/login";
    protected override string BaseSearchUrl => "https://sou.zhaopin.com/jobs/searchresult.ashx?";
    protected override string DataFileName => "zhilian_data.json";
    protected override string CookieFileName => "zhilian_cookie.json";



    // 实现抽象方法
    public override async Task<bool> IsLoginRequiredAsync()
    {
        try
        {
            var page = PlaywrightUtil.GetPageObject();
            // 统一通过平台登录检测器核验登录后的账户入口，避免已登录仍被拦截。
            return !await PlaywrightUtil.CheckLoginStatus(page, "zhaopin.com", SearchSelectors.LoadLoginIndicator("zhilian"));
        }
        catch (Exception ex)
        {
            LogWarningToUI("检查登录状态时发生异常", ex);
            return true;
        }
    }

    protected override async Task ScanLoginAsync(CancellationToken cancellationToken)
    {
        try
        {
            LogToUI("等待智联登录完成...");
            var page = PlaywrightUtil.GetPageObject();
            await page.GotoAsync(LoginUrl).WaitAsync(cancellationToken);
            var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                page, GetCookieFilePath(), "zhaopin.com", SearchSelectors.LoadLoginIndicator("zhilian"),
                cancellationToken: cancellationToken);
            if (!loginConfirmed)
            {
                throw new TimeoutException("未能通过智联页面标志确认登录；请检查登录页面或完成验证后重试。");
            }
            LogToUI("扫码登录成功");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogErrorToUI("扫码登录异常", ex);
            throw;
        }
    }

    protected override SearchCriteria GetSearchCriteria()
    {
        return CreateSearchCriteria(
            _zhilianConfig.Keywords,
            new List<string> { _zhilianConfig.CityCode },
            _zhilianConfig.Salary,
            _appConfig.AI?.BaseUrl != null && !string.IsNullOrEmpty(_appConfig.AI.ApiKey),
            "您好，我对这个职位很感兴趣，希望能有机会进一步沟通。"
        );
    }

    protected override void DisplayConfigInfo()
    {
        LogToUI("=== 智联招聘配置信息 ===");
        LogToUI($"关键词: {string.Join(", ", _zhilianConfig.Keywords)}");
        LogToUI($"工作地区: {_zhilianConfig.CityCode}");
        LogToUI($"薪资范围: {string.Join(", ", _zhilianConfig.Salary)}");
        LogToUI("=================");
    }
    protected override async Task<List<Job>> DoWork(SearchCriteria criteria, CancellationToken cancellationToken)
    {
        List<Job> resultJobs = new List<Job>();
        for (int pageNum = 1; pageNum <= _maxPage; pageNum++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var selectors = SearchSelectors.Load("zhilian");
            var jobListLocator = await SearchJobListAsync(criteria, pageNum, selectors, cancellationToken);
            if (jobListLocator == null)
            {
                _logger.LogWarning("未找到职位列表");

                return resultJobs;
            }
            _logger.LogInformation("找到 {Count} 个职位卡片", await jobListLocator.CountAsync());
            // 4. 解析并投递职位
            _logger.LogInformation("开始解析和投递职位...");
            var jobs = await ParseAndApplyJobsAsync(jobListLocator, criteria, selectors, cancellationToken);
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
    private async Task<ILocator?> SearchJobListAsync(SearchCriteria criteria, int pageNum, System.Text.Json.JsonElement selectors, CancellationToken cancellationToken)
    {
        var page = PlaywrightUtil.GetPageObject();


        // 构建搜索URL
        var searchUrl = BuildSearchUrl(criteria, pageNum);
        LogToUI($"智联招聘搜索URL: {searchUrl}");

        cancellationToken.ThrowIfCancellationRequested();
        await page.GotoAsync(searchUrl).WaitAsync(cancellationToken);
        await Task.Delay(3000, cancellationToken); // 等待页面加载，同时允许停止


        var sort = page.Locator(selectors.GetProperty("sortLatest").GetString()!);
        if (await sort.CountAsync() > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await sort.First.ClickAsync().WaitAsync(cancellationToken);
        }



        // 查找职位列表容器
        var listSelector = selectors.GetProperty("resultContainer").GetString()!;


        try
        {
            var locator = page.Locator(listSelector);
            if (await locator.CountAsync() > 0)
            {
                LogToUI("找到智联招聘职位列表容器");
                return locator;
            }
            else
            {
                return null;
            }
        }
        catch (Exception ex)
        {
            LogWarningToUI("智联招聘选择职位列表容器时失败", ex);
            return null;
        }





    }

    private async Task<List<Job>> ParseAndApplyJobsAsync(ILocator jobListLocator, SearchCriteria criteria, System.Text.Json.JsonElement selectors, CancellationToken cancellationToken)
    {
        var appliedJobs = new List<Job>();

        try
        {
            var page = PlaywrightUtil.GetPageObject();
            // jobListLocator 是左侧列表容器；岗位数必须从容器内的 job-card 统计。
            var jobCards = jobListLocator.Locator(selectors.GetProperty("resultItem").GetString()!);
            var jobCount = await jobCards.CountAsync();
            var fieldsJson = selectors.GetProperty("fields").GetRawText();
            var noGrowthScrolls = 0;
            LogToUI($"智联搜索结果首批职位数: {jobCount}");
            for (int i = 0; ; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                jobCount = await jobCards.CountAsync();
                if (i >= jobCount)
                {
                    await ScrollJobListToLoadMoreAsync(jobListLocator, cancellationToken);
                    await Task.Delay(1200, cancellationToken);
                    var loadedCount = await jobCards.CountAsync();
                    if (loadedCount > jobCount)
                    {
                        LogToUI($"滚动加载到新岗位，当前共 {loadedCount} 个");
                        noGrowthScrolls = 0;
                    }
                    else
                    {
                        noGrowthScrolls++;
                        LogToUI($"滚动加载岗位等待中（{noGrowthScrolls}/3），当前岗位数 {loadedCount}");
                        if (noGrowthScrolls >= 3)
                            break;
                    }

                    // 下一轮从本次加载前的末尾继续，避免跳过刚追加的第一条岗位。
                    i = jobCount - 1;
                    continue;
                }
                noGrowthScrolls = 0;

                try
                {
                    // 新版智联使用左右分栏：激活左侧卡片后，右侧详情面板更新。
                    var jobCard = jobCards.Nth(i);
                    var cardJob = await ParseZhilianJobCardAsync(jobCard, fieldsJson);
                    if (cardJob == null || string.IsNullOrWhiteSpace(cardJob.JobName))
                    {
                        LogWarningToUI($"第 {i + 1} 个智联岗位卡片未识别到标题，跳过");
                        continue;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    await jobCard.ScrollIntoViewIfNeededAsync().WaitAsync(cancellationToken);
                    await jobCard.ClickAsync(new LocatorClickOptions { Timeout = 5000 }).WaitAsync(cancellationToken);
                    var detailContent = page.Locator(Locators.JobDescription).First;
                    await detailContent.WaitForAsync(new LocatorWaitForOptions
                    {
                        State = WaitForSelectorState.Visible,
                        Timeout = 10000
                    }).WaitAsync(cancellationToken);
                    if (!await WaitForSelectedJobTitleAsync(page, cardJob.JobName, cancellationToken))
                    {
                        LogWarningToUI($"点击后右侧详情没有切换到岗位「{cardJob.JobName}」，跳过以避免处理错岗位");
                        continue;
                    }

                    // 读取右侧当前选中岗位的详情，不再为每个岗位新开标签页。
                    var job = await GetJobDetailInfo(page);
                    if (string.IsNullOrWhiteSpace(job.JobName) || string.IsNullOrWhiteSpace(job.CompanyName))
                    {
                        LogWarningToUI($"第 {i + 1} 个岗位的右侧详情未识别到职位名称或公司，跳过");
                        continue;
                    }

                    // 详情面板通常带有岗位详情链接；卡片自身有链接时优先采用卡片链接。
                    if (string.IsNullOrWhiteSpace(cardJob.Href))
                        cardJob.Href = await GetSelectedJobDetailUrlAsync(page);
                    if (!TryNormalizeZhilianJobUrl(page.Url, cardJob.Href, out var jobUrl))
                    {
                        LogWarningToUI($"第 {i + 1} 个岗位无法取得稳定的智联详情链接，跳过");
                        continue;
                    }
                    job.Href = jobUrl;

                    if (!TitlesReferToSameJob(cardJob.JobName, job.JobName))
                    {
                        LogWarningToUI($"点击的岗位卡片与右侧详情标题不一致，跳过：卡片「{cardJob.JobName}」，详情「{job.JobName}」");
                        continue;
                    }

                    // 城市和薪资属于可结构化比较的硬条件，使用配置直接判断，不交给 AI 猜测。
                    var expectedCity = NormalizeLocation(_zhilianConfig.CityCode);
                    var actualCity = NormalizeLocation(job.JobArea);
                    if (!string.IsNullOrWhiteSpace(expectedCity) && !string.IsNullOrWhiteSpace(actualCity) &&
                        !actualCity.Contains(expectedCity, StringComparison.OrdinalIgnoreCase))
                    {
                        var reason = $"工作地点不符合要求：期望 { _zhilianConfig.CityCode }，实际 {job.JobArea}";
                        await MarkJobAsViewedAsync(job, reason);
                        LogToUI($"跳过并记录地点不匹配岗位: {job.CompanyName} - {job.JobName}，{reason}");
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(actualCity))
                    {
                        LogWarningToUI($"岗位地点信息缺失，跳过投递并待人工确认: {job.CompanyName} - {job.JobName}");
                        continue;
                    }

                    var salaryDecision = EvaluateSalary(job.Salary, _zhilianConfig.Salary);
                    if (salaryDecision.Status == SalaryMatchStatus.Mismatch)
                    {
                        await MarkJobAsViewedAsync(job, salaryDecision.Reason);
                        LogToUI($"跳过并记录薪资不匹配岗位: {job.CompanyName} - {job.JobName}，{salaryDecision.Reason}");
                        continue;
                    }
                    if (salaryDecision.Status == SalaryMatchStatus.Unknown)
                    {
                        LogWarningToUI($"岗位薪资无法解析，跳过投递并待人工确认: {job.CompanyName} - {job.JobName}，页面薪资「{job.Salary}」，配置范围「{_zhilianConfig.Salary}」");
                        continue;
                    }

                    LogToUI($"成功解析职位 {i + 1}: {job.JobName} - {job.CompanyName}");

                    // 检查黑名单
                    if (await IsJobInBlacklist(job))
                    {
                        LogToUI($"跳过黑名单职位: {job.CompanyName} - {job.JobName}");
                        continue;
                    }

                    // 检查是否已投递
                    if (await IsJobAlreadyApplied(job))
                    {
                        LogToUI($"跳过已投递职位: {job.CompanyName} - {job.JobName}");
                        continue;
                    }

                    if (await IsJobViewedByNameAsync(job))
                    {
                        LogToUI($"跳过浏览过并不合适的岗位: {job.CompanyName} - {job.JobName}");
                        continue;

                    }



                    if (IsFilteredByKeywords(job))
                    {
                        var matchedFilter = criteria.FilterKeywords?
                            .FirstOrDefault(keyword => !string.IsNullOrWhiteSpace(keyword) &&
                                job.JobName.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase));
                        var reason = string.IsNullOrWhiteSpace(matchedFilter)
                            ? "岗位名称命中排除关键词过滤规则"
                            : $"岗位名称命中排除关键词：{matchedFilter.Trim()}";
                        await MarkJobAsViewedAsync(job, reason);
                        LogToUI($"跳过并记录不合适岗位: {job.CompanyName} - {job.JobName}，原因：{reason}");
                        continue;
                    }



                    // 投递职位
                    var applyResult = await ApplyJobAsync(page, criteria, job, cancellationToken);
                    StopBatchIfRequired(applyResult);
                    if (applyResult.Success)
                    {
                        await MarkJobAsAppliedAsync(job);
                        appliedJobs.Add(job);
                        LogToUI($"✅ 成功投递: {job.CompanyName} - {job.JobName}");
                    }
                    else
                    {
                        LogWarningToUI($"投递失败: {job.CompanyName} - {job.JobName}, 原因: {applyResult.Message}");
                    }

                    // 投递间隔
                    await SafeDelayAsync(2, cancellationToken); // 默认2秒间隔
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not (JobMatchStoppedException or SubmissionUncertainException))
                {
                    LogWarningToUI($"解析第 {i + 1} 个职位卡片失败", ex);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (JobMatchStoppedException or SubmissionUncertainException))
        {
            LogErrorToUI("智联招聘解析和投递过程中发生错误", ex);
        }

        return appliedJobs;
    }

    private static async Task ScrollJobListToLoadMoreAsync(ILocator jobListLocator, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await jobListLocator.EvaluateAsync<bool>("""
            element => {
              const candidates = [element, ...element.querySelectorAll('*')];
              const target = candidates
                .filter(node => node.scrollHeight > node.clientHeight + 8 &&
                  /(auto|scroll)/i.test(getComputedStyle(node).overflowY))
                .sort((a, b) => (b.scrollHeight - b.clientHeight) - (a.scrollHeight - a.clientHeight))[0] || element;
              target.scrollTo({ top: target.scrollHeight, behavior: 'instant' });
              target.dispatchEvent(new Event('scroll', { bubbles: true }));
              return true;
            }
            """).WaitAsync(cancellationToken);
    }

    private static string NormalizeLocation(string? location)
    {
        return Regex.Replace(location ?? string.Empty, @"[\s·•,，。]", string.Empty)
            .Replace("市", string.Empty, StringComparison.Ordinal)
            .Replace("省", string.Empty, StringComparison.Ordinal);
    }

    private enum SalaryMatchStatus
    {
        Match,
        Mismatch,
        Unknown
    }

    private sealed record SalaryMatchDecision(SalaryMatchStatus Status, string Reason);

    private static SalaryMatchDecision EvaluateSalary(string? actualSalary, string? configuredRange)
    {
        if (string.IsNullOrWhiteSpace(configuredRange) ||
            configuredRange.Contains("不限", StringComparison.OrdinalIgnoreCase))
            return new SalaryMatchDecision(SalaryMatchStatus.Match, "未设置薪资硬性范围");

        var expectedValues = Regex.Matches(configuredRange ?? string.Empty, @"\d+(?:\.\d+)?")
            .Select(match => double.Parse(match.Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        if (expectedValues.Count < 2 || string.IsNullOrWhiteSpace(actualSalary) ||
            actualSalary.Contains("不限", StringComparison.OrdinalIgnoreCase))
            return new SalaryMatchDecision(SalaryMatchStatus.Unknown, "薪资条件未配置或页面薪资无法识别");

        static double ToThousands(double value) => value >= 1000 ? value / 1000d : value;
        var expectedMin = ToThousands(expectedValues[0]);
        var expectedMax = ToThousands(expectedValues[1]);

        var range = Regex.Match(actualSalary,
            @"(?<min>\d+(?:\.\d+)?)\s*(?<minUnit>万|[kK]|千)?\s*[-–—~～至]\s*(?<max>\d+(?:\.\d+)?)\s*(?<maxUnit>万|[kK]|千|元)?");
        if (!range.Success)
            return new SalaryMatchDecision(SalaryMatchStatus.Unknown, "页面薪资不是可识别的范围");

        var min = double.Parse(range.Groups["min"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var max = double.Parse(range.Groups["max"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var unit = range.Groups["maxUnit"].Success
            ? range.Groups["maxUnit"].Value
            : range.Groups["minUnit"].Value;
        var factor = unit == "万" ? 10d : unit is "千" or "元" ? 0.001d : 1d;
        if (string.IsNullOrEmpty(unit))
        {
            min = ToThousands(min);
            max = ToThousands(max);
        }
        else
        {
            min *= factor;
            max *= factor;
        }

        if (max < expectedMin)
            return new SalaryMatchDecision(SalaryMatchStatus.Mismatch, $"薪资低于期望范围：页面 {actualSalary}，期望 {_zhilianConfigSalaryLabel(expectedMin, expectedMax)}");
        if (min > expectedMax)
            return new SalaryMatchDecision(SalaryMatchStatus.Mismatch, $"薪资高于配置上限：页面 {actualSalary}，期望 {_zhilianConfigSalaryLabel(expectedMin, expectedMax)}");

        return new SalaryMatchDecision(SalaryMatchStatus.Match, "薪资符合配置范围");
    }

    private static string _zhilianConfigSalaryLabel(double min, double max) => $"{min:0.##}-{max:0.##}K";

    /// <summary>
    /// 解析智联招聘职位卡片
    /// </summary>
    private async Task<Job?> ParseZhilianJobCardAsync(ILocator jobCard, string fieldsJson)
    {
        try
        {
            var data = await jobCard.EvaluateAsync<System.Text.Json.JsonElement>("""
                (element, fieldsJson) => {
                  const fields = JSON.parse(fieldsJson);
                  const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                  const first = selectors => {
                    for (const selector of selectors) {
                      const node = element.querySelector(selector);
                      const text = norm(node?.innerText || node?.textContent);
                      if (text) return text;
                    }
                    return '';
                  };
                  const anchor = element.querySelector(fields.link.join(","));
                  const rawUrl = anchor?.getAttribute('href') || element.getAttribute('data-url') || element.getAttribute('data-href') || '';
                  let url = '';
                  try {
                    const parsed = new URL(rawUrl, location.href);
                    if (/(^|\.)zhaopin\.com$/i.test(parsed.hostname) && /(^|\/)(jobdetail|job_detail)\//i.test(parsed.pathname)) url = parsed.href;
                  } catch {}
                  return {
                    title: first(fields.title) || norm((element.innerText || element.textContent || '').split('\n')[0]),
                    company: first(fields.company),
                    salary: first(fields.salary),
                    location: first(fields.location),
                    tags: first(fields.tags),
                    text: norm(element.innerText || element.textContent),
                    url
                  };
                }
                """, fieldsJson);

            string ReadText(string name) => data.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;
            var job = new Job
            {
                JobName = ReadText("title"),
                CompanyName = ReadText("company"),
                Salary = ReadText("salary"),
                JobArea = ReadText("location"),
                CompanyTag = ReadText("tags"),
                JobInfo = ReadText("text"),
                Href = ReadText("url")
            };

            // 验证必要字段
            if (string.IsNullOrEmpty(job.JobName) && string.IsNullOrEmpty(job.CompanyName))
            {
                LogWarningToUI("智联招聘职位信息完全为空，跳过此卡片");
                return null;
            }

            return job;
        }
        catch (Exception ex)
        {
            LogErrorToUI("解析智联招聘职位卡片失败", ex);
            return null;
        }
    }

    private static async Task<string> GetSelectedJobDetailUrlAsync(IPage page)
    {
        return await page.EvaluateAsync<string>("""
            () => {
              const detail = document.querySelector('.job-description__content');
              const roots = [detail, detail?.parentElement, detail?.parentElement?.parentElement, document];
              for (const root of roots) {
                if (!root) continue;
                for (const anchor of root.querySelectorAll("a[href*='/jobdetail/'],a[href*='/job_detail/']")) {
                  try {
                    const url = new URL(anchor.getAttribute('href'), location.href);
                    if (/(^|\.)zhaopin\.com$/i.test(url.hostname) && /(^|\/)(jobdetail|job_detail)\//i.test(url.pathname)) return url.href;
                  } catch {}
                }
              }
              return '';
            }
            """);
    }

    private static bool TryNormalizeZhilianJobUrl(string baseUrl, string? candidate, out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) ||
            !Uri.TryCreate(baseUri, candidate, out var jobUri) ||
            !(jobUri.Host.Equals("zhaopin.com", StringComparison.OrdinalIgnoreCase) ||
              jobUri.Host.EndsWith(".zhaopin.com", StringComparison.OrdinalIgnoreCase)) ||
            !System.Text.RegularExpressions.Regex.IsMatch(jobUri.AbsolutePath, @"(?:^|/)(?:jobdetail|job_detail)/",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return false;

        normalizedUrl = jobUri.GetLeftPart(UriPartial.Path);
        return true;
    }

    private static bool TitlesReferToSameJob(string cardTitle, string detailTitle)
    {
        static string Normalize(string value) => System.Text.RegularExpressions.Regex.Replace(
            value ?? string.Empty, @"[\s\p{P}\p{S}]", string.Empty).ToLowerInvariant();

        var card = Normalize(cardTitle);
        var detail = Normalize(detailTitle);
        return card.Length > 0 && detail.Length > 0 &&
               (card.Equals(detail, StringComparison.Ordinal) || card.Contains(detail, StringComparison.Ordinal) || detail.Contains(card, StringComparison.Ordinal));
    }

    private static async Task<bool> WaitForSelectedJobTitleAsync(IPage page, string expectedTitle, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var titleLocator = page.Locator(Locators.JobTitle).First;
        while (!cancellationToken.IsCancellationRequested && DateTime.UtcNow < deadline)
        {
            try
            {
                if (await titleLocator.IsVisibleAsync())
                {
                    var currentTitle = (await titleLocator.InnerTextAsync()).Trim();
                    if (TitlesReferToSameJob(expectedTitle, currentTitle)) return true;
                }
            }
            catch (PlaywrightException)
            {
                // The SPA may replace the detail panel while the card click is being handled.
            }

            await page.WaitForTimeoutAsync(200);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return false;
    }



    /// <summary>
    /// 获取职位详情信息
    /// </summary>
    private async Task<Job> GetJobDetailInfo(IPage detailPage)
    {
        var jobInfo = new Job
        {
            Recruiter = "智联招聘"
        };

        try
        {
            // 获取职位名称
            var jobTitleElement = detailPage.Locator(Locators.JobTitle);
            if (await jobTitleElement.CountAsync() > 0)
            {
                jobInfo.JobName = await jobTitleElement.First.InnerTextAsync();
            }

            // 获取公司名称
            var companyNameElement = detailPage.Locator(Locators.CompanyName);
            if (await companyNameElement.CountAsync() > 0)
            {
                jobInfo.CompanyName = await companyNameElement.First.InnerTextAsync();
            }

            // 获取薪资
            var salaryElement = detailPage.Locator(Locators.JobSalary);
            if (await salaryElement.CountAsync() > 0)
            {
                jobInfo.Salary = await salaryElement.First.InnerTextAsync();
            }

            // 新版详情页将地点、经验、学历等放在 job-detail-summary__tag 中。
            var locationElement = detailPage.Locator(Locators.JobLocation);
            if (await locationElement.CountAsync() > 0)
            {
                var summaryTags = await locationElement.AllInnerTextsAsync();
                var locationText = summaryTags.FirstOrDefault()?.Trim() ?? string.Empty;
                jobInfo.JobArea = ParseJobArea(locationText);
                var education = ParseEducation(string.Join(" ", summaryTags));
                // 将学历信息添加到职位信息中
                if (!string.IsNullOrEmpty(education))
                {
                    jobInfo.JobInfo = $"学历要求: {education}\n" + (jobInfo.JobInfo ?? "");
                }
            }

            // 复用智联浏览器实现的 JD 提取，保留独立运行使用的岗位字段。
            var description = await ZhilianBrowserOperations.ReadDescriptionAsync(detailPage);
            if (!string.IsNullOrWhiteSpace(description))
                jobInfo.JobInfo = (jobInfo.JobInfo ?? "") + $"\n\n职位描述:\n{description}";

            LogToUI($"获取职位信息成功：【{jobInfo.CompanyName}】-【{jobInfo.JobName}】-【{jobInfo.Salary}】-【{jobInfo.JobArea}】");
        }
        catch (Exception ex)
        {
            LogWarningToUI("获取职位详情信息时发生异常", ex);
        }

        return jobInfo;
    }


    /// <summary>
    /// 解析工作地点信息
    /// </summary>
    private string ParseJobArea(string locationText)
    {
        if (string.IsNullOrEmpty(locationText))
            return "";

        try
        {

            // 工作地点通常是第一个部分，后面跟着经验要求
            var lines = locationText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 0)
            {
                var firstLine = lines[0].Trim();
                // 移除可能的时间、经验等后缀
                var area = firstLine.Split(new[] { "3-5年", "1-3年", "5-10年", "经验", "年" }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                return area;
            }
        }
        catch (Exception ex)
        {
            LogWarningToUI("解析工作地点时发生异常", ex);
        }

        return locationText;
    }

    /// <summary>
    /// 解析学历信息
    /// </summary>
    private string ParseEducation(string locationText)
    {
        if (string.IsNullOrEmpty(locationText))
            return "";

        try
        {
            // 从文本中查找学历关键词
            var educationKeywords = new[] { "本科", "大专", "硕士", "博士", "中专", "高中", "初中", "不限" };

            foreach (var keyword in educationKeywords)
            {
                if (locationText.Contains(keyword))
                {
                    return keyword;
                }
            }
        }
        catch (Exception ex)
        {
            LogWarningToUI("解析学历信息时发生异常", ex);
        }

        return "";
    }



    public override async Task<List<Job>> SearchJobsAsync(SearchCriteria criteria)
    {
        var jobs = new List<Job>();

        try
        {
            var page = PlaywrightUtil.GetPageObject();

            foreach (var keyword in criteria.Keywords)
            {
                var selectors = SearchSelectors.Load("zhilian");
                var fieldsJson = selectors.GetProperty("fields").GetRawText();
                var searchUrl = GetSearchUrl(keyword, 1);
                await page.GotoAsync(searchUrl);
                await page.WaitForSelectorAsync(selectors.GetProperty("resultContainer").GetString()!, new PageWaitForSelectorOptions { Timeout = 10000 });

                var jobCards = page.Locator(selectors.GetProperty("resultItem").GetString()!);
                var jobCount = await jobCards.CountAsync();

                int maxCount = Math.Min(jobCount, _maxPage); // 限制搜索结果数量

                for (int i = 0; i < maxCount; i++)
                {
                    try
                    {
                        var jobCard = jobCards.Nth(i);
                        var job = await ParseZhilianJobCardAsync(jobCard, fieldsJson);

                        if (job != null)
                        {
                            jobs.Add(job);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogWarningToUI($"获取第{i}个职位信息时发生异常", ex);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorToUI("搜索职位时发生异常", ex);
        }

        return jobs;
    }

    public async Task<ApplyResult> ApplyJobAsync(IPage detailPage, SearchCriteria searchCriteria, Job job, CancellationToken cancellationToken = default)
    {
        // 点击和读取回执只执行一次。
        return await ExecuteApplyOnceAsync(
            async () => await ApplyJobInternalAsync(detailPage, searchCriteria, job, cancellationToken),
            "投递职位",
            cancellationToken: cancellationToken);
    }

    private async Task<ApplyResult> ApplyJobInternalAsync(IPage detailPage, SearchCriteria criteria, Job job, CancellationToken cancellationToken)
    {
        var result = new ApplyResult { Success = false };

        var clickStarted = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            //判断是否符合AI筛选
            if (criteria.EnableAI)
            {
                string filter = string.Join(",", _appConfig.FilterKeywords);
                string keywords = string.Join(" ", criteria.Keywords);
                var aiResult = await EvaluateJobAsync(job, keywords, "", filter, cancellationToken);
                if (aiResult.Status != JobMatchStatus.Matched)
                {

                    return new ApplyResult { JobMatch = aiResult, Message = aiResult.Reason };
                }
            }



            // 查找投递按钮
            var applyButton = await ZhilianBrowserOperations.GetApplyButtonAsync(detailPage);
            if (await applyButton.CountAsync() == 1 && await applyButton.First.IsEnabledAsync())
            {
                // 一旦开始点击投递，就继续读取平台回执，避免把已提交的结果误报成可重试。
                cancellationToken.ThrowIfCancellationRequested();
                var previousPages = detailPage.Context.Pages.ToHashSet();
                clickStarted = true;
                try { await applyButton.First.ClickAsync(); }
                catch (PlaywrightException) { /* 点击可能已生效，继续查回执。 */ }
                catch (TimeoutException) { /* 点击可能已生效，继续查回执。 */ }

                var feedback = await ZhilianSubmissionFeedback.WaitForSuccessAsync(detailPage, previousPages);
                if (feedback is { } receipt)
                {
                    result.Success = true;
                    result.Message = receipt.Text;
                    try
                    {
                        var closeButton = receipt.Page.Locator(Locators.DeliverySuccessCloseButton).First;
                        if (await closeButton.IsVisibleAsync())
                            await closeButton.ClickAsync(new() { Timeout = 1000 });
                    }
                    catch (PlaywrightException)
                    {
                        // 关闭弹窗只是界面清理，已确认的投递结果仍然有效。
                    }
                    catch (TimeoutException)
                    {
                        // 页面变化时保留已读取的成功回执。
                    }
                }

                if (!result.Success)
                {
                    var feedbackTexts = new List<string>();
                    foreach (var resultPage in ZhilianSubmissionFeedback.GetResultPages(detailPage, previousPages))
                    {
                        var modal = resultPage.Locator(Locators.DeliverySuccessModal);
                        if (await modal.CountAsync() > 0)
                            feedbackTexts.Add(await modal.First.InnerTextAsync());
                    }
                    var feedbackText = string.Join("\n", feedbackTexts);

                    var limitIndicators = new[] { "达到上限", "今日投递已达上限", "投递限制" };
                    if (limitIndicators.Any(indicator => feedbackText.Contains(indicator, StringComparison.Ordinal)))
                    {
                        result.Message = "投递限制：今日投递已达上限";
                        _isLimit = true;
                    }
                    else
                    {
                        result.RequiresVerification = true;
                        result.Message = string.IsNullOrWhiteSpace(feedbackText)
                            ? "投递状态未知，未检测到“已向对方发送简历和打招呼语”成功弹窗"
                            : $"投递状态未知，反馈内容：{feedbackText.Trim()}";
                    }
                }

                // 仅成功时恢复到岗位页；失败或状态未知时保留网站页面，方便人工查看反馈。
                if (result.Success && !detailPage.IsClosed)
                    await detailPage.BringToFrontAsync();
            }
            else
            {
                result.Message = "未找到投递按钮";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (!result.Success)
            {
                result.RequiresVerification = clickStarted;
                result.Message = $"投递异常: {ex.Message}";
            }
            _logger.LogError(ex, "投递职位时发生异常");
        }

        return result;
    }

    // 私有辅助方法
    private string BuildSearchUrl(SearchCriteria criteria, int page)
    {
        var keyword = criteria.Keywords.FirstOrDefault() ?? "";
        var cityCode = ZhilianEnumsExtensions.GetCityCodeByName(_zhilianConfig.CityCode);

        return BaseSearchUrl +
               $"jl={cityCode}" +
               $"&kw={Uri.EscapeDataString(keyword)}" +
               $"&sl={Uri.EscapeDataString(_zhilianConfig.Salary)}" +
               $"&p={page}" +
               $"&we=0510";
    }

    private string GetSearchUrl(string keyword, int pageNum)
    {
        var cityCode = ZhilianEnumsExtensions.GetCityCodeByName(_zhilianConfig.CityCode);

        return BaseSearchUrl +
               $"jl={cityCode}" +
               $"&kw={Uri.EscapeDataString(keyword)}" +
               $"&p={pageNum}" +
               $"&sm={Uri.EscapeDataString(_zhilianConfig.Salary)}";
    }
}
