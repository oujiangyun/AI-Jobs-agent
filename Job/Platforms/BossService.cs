using JobsManage.AI;
using JobsManage.Interfaces;
using JobsManage.Models;
using JobsManage.Services;
using JobsManage.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Windows.Input;
using static JobsManage.Enums.BossEnums;

namespace JobsManage.Platforms;

/// <summary>
/// Boss直聘自动化服务 - 重构版本，实现统一接口
/// </summary>
public class BossService : BaseJobPlatformService
{
    // 独立运行和 WPF CLI 使用同一平台浏览器能力。
    public static IJobPlatformBrowserOperations Browser { get; } =
        new PlatformBrowserOperations(() => new("zhipin.com", "https://www.zhipin.com/", "https://www.zhipin.com/", "Data/boss_cookie.json", "a[href*='/web/boss/chat'], a[href*='/web/boss/recommend'], .nav-figure", "BOSS直聘"));

    public override IJobPlatformBrowserOperations BrowserOperations => Browser;

    private readonly BossConfig _bossConfig;
    private readonly AppConfig _appConfig;

    // 平台特定常量
    public override string PlatformName => "Boss直聘";
    protected override string LoginUrl => "https://www.zhipin.com/web/user/?ka=header-login";
    protected override string BaseSearchUrl => "https://www.zhipin.com/web/geek/job?";
    protected override string DataFileName => "boss_data.json";
    protected override string CookieFileName => "boss_cookie.json";
    private const string _Platform = "boss";
    private const string HomeUrl = "https://www.zhipin.com";
    private readonly Action<string>? _uiLogAction;
    // 页面元素选择器
    private static class Locators
    {
        public const string JobListContainer = "//ul[contains(@class, 'rec-job-list')]";
        public const string JobCard = "//ul[contains(@class, 'rec-job-list')]//li[contains(@class, 'job-card-box')]";
        public const string JobDetailBox = "div[class*='job-detail-box']";
        public const string JobName = "span[class*='job-name']";
        public const string JobSalary = "span.job-salary";
        public const string TagList = "ul[class*='tag-list'] > li";
        public const string JobDesc = "p.desc";
        public const string BossInfoAttr = "div[class*='boss-info-attr']";
        public const string MoreJobBtn = "a.more-job-btn";
        public const string ChatBtn = "a.btn-startchat, a.op-btn-chat";
        public const string ChatInput = "div#chat-input.chat-input[contenteditable='true'], textarea.input-area";
        public const string SendBtn = "div.send-message, button[type='send'].btn-send, button.btn-send";
        public const string LoginBtn = "a.nav-login-btn";
        public const string LoginScanSwitch = "a.login-scan-switch";
        public const string HR_ACTIVE_TIME = "//span[@class='boss-active-time']";
    }

    public BossService(
        HttpClient httpClient,
        ILogger<BossService> logger,
        CSharpAIService aiService,
        AppConfig appConfig,
        DataManager? dataManager = null,
        Action<string>? uiLogAction = null,
        RetryService? retryService = null) : base(httpClient, logger, aiService, uiLogAction, dataManager, retryService)
    {
        _appConfig = appConfig;
        _bossConfig = appConfig.Boss;
        _uiLogAction = uiLogAction;
    }

    protected override SearchCriteria GetSearchCriteria()
    {
        return new SearchCriteria
        {
            Keywords = _bossConfig.Keywords,
            Cities = _bossConfig.CityCode,
            SalaryRange = _bossConfig.Salary,
            Experience = _bossConfig.Experience,
            EnableAI = _bossConfig.EnableAI,
            DefaultGreeting = _bossConfig.SayHi,
            FilterKeywords = _appConfig.FilterKeywords
        };
    }

    protected override void DisplayConfigInfo()
    {
        LogToUI($"=== {PlatformName}配置信息 ===");
        LogToUI($"关键词: {string.Join(", ", _bossConfig.Keywords)}");
        LogToUI($"城市: {string.Join(", ", _bossConfig.CityCode)}");
        LogToUI($"薪资范围: {_bossConfig.Salary}");
        LogToUI("=================");
    }

    public override async Task<bool> IsLoginRequiredAsync()
    {
        try
        {
            var page = PlaywrightUtil.GetPageObject();

            // 先尝试访问主页
            await page.GotoAsync(HomeUrl);
            await Task.Delay(2000);

            // 检查是否有登录按钮
            var loginBtnLocator = page.Locator(Locators.LoginBtn);
            if (await loginBtnLocator.CountAsync() > 0)
            {
                var text = await loginBtnLocator.TextContentAsync();
                if (text != null && text.Contains("登录"))
                {
                    LogToUI("检测到登录按钮，需要登录");
                    return true;
                }
            }

            // 检查是否能访问职位列表页面
            try
            {
                await page.GotoAsync(BaseSearchUrl + "city=101280600"); // 测试广州
                await Task.Delay(2000);

                var jobListLocator = page.Locator(Locators.JobListContainer);
                if (await jobListLocator.CountAsync() > 0)
                {
                    LogToUI("已登录，可以访问职位列表");
                    return false;
                }
                else
                {
                    LogToUI("无法访问职位列表，需要登录");
                    return true;
                }
            }
            catch (Exception ex)
            {
                LogWarningToUI("检查登录状态时发生异常，假设需要登录", ex);
                return true;
            }
        }
        catch (Exception ex)
        {
            LogErrorToUI("检查登录状态失败", ex);
            return true;
        }
    }

    /// <summary>
    /// 执行工作流程
    /// </summary>
    /// <param name="criteria"></param>
    /// <returns></returns>

    protected override async Task<List<Job>> DoWork(SearchCriteria criteria, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<Job> resultJobs = new List<Job>();
        var jobListLocator = await SearchJobListAsync(criteria, cancellationToken);
        if (jobListLocator == null)
        {
            _logger.LogWarning("未找到职位列表");

            return new List<Job>();
        }
        _logger.LogInformation("找到 {Count} 个职位卡片", jobListLocator.CountAsync());
        //  解析并投递职位
        _logger.LogInformation("开始解析和投递职位...");
        resultJobs = await ParseAndApplyJobsAsync(jobListLocator, criteria, cancellationToken);
        // 设置结果
      
        if (resultJobs.Count >= criteria.MaxApplyCount)
        {//达到最大投递数，停止

            LogWarningToUI("达到最大投递数，停止运行");
            return resultJobs;
        }
        return resultJobs;
    }

    protected override async Task ScanLoginAsync(CancellationToken cancellationToken)
    {
        var page = PlaywrightUtil.GetPageObject();
        await page.GotoAsync(HomeUrl + "/web/user/?ka=header-login").WaitAsync(cancellationToken);
        await Task.Delay(1000, cancellationToken);

        try
        {
            var scanButton = page.Locator(Locators.LoginScanSwitch);
            await scanButton.ClickAsync();

            bool login = false;
            var startTime = DateTime.Now;
            var timeout = TimeSpan.FromMinutes(10);

            while (!login)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (DateTime.Now - startTime >= timeout)
                {
                    throw new TimeoutException("登录超时");
                }

                try
                {
                    var jobList = page.Locator(Locators.JobListContainer);
                    if (await jobList.IsVisibleAsync())
                    {
                        login = true;
                        LogToUI("用户已登录！");
                        await PlaywrightUtil.SaveCookies(GetCookieFilePath());
                        break;
                    }
                }
                catch (Exception e)
                {
                    LogErrorToUI("检测元素时异常", e);
                }
                await Task.Delay(2000, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            LogErrorToUI("登录失败", e);
            throw;
        }
    }

    public override async Task<List<Job>> SearchJobsAsync(SearchCriteria criteria)
    {
        var jobs = new List<Job>();
        // 简化实现，返回空列表
        return jobs;
    }

    public async Task<ApplyResult> ApplyJobAsync(Job job, string message, CancellationToken cancellationToken = default)
    {
        // 点击和读取回执只执行一次。
        return await ExecuteApplyOnceAsync(
            async () => await ApplyJobInternalAsync(job, message, cancellationToken),
            "投递职位",
            $"{job.CompanyName} - {job.JobName}", cancellationToken);
    }


    private async Task<Job?> ExtractJobInfo(ILocator detailBox)
    {
        try
        {
            // 岗位名称
            var jobName = await SafeText(detailBox, Locators.JobName);
            if (string.IsNullOrEmpty(jobName)) return null;

            // 薪资
            var jobSalaryRaw = await SafeText(detailBox, Locators.JobSalary);
            var jobSalary = DecodeSalary(jobSalaryRaw);

            // 城市/经验/学历标签
            var tags = await SafeAllText(detailBox, Locators.TagList);

            // 岗位描述
            var jobDesc = await SafeText(detailBox, Locators.JobDesc);

            // Boss信息
            //var bossNameRaw = await SafeText(detailBox, Locators.BossName);
            //var bossInfo = SplitBossName(bossNameRaw);
            //var bossName = await SafeText(detailBox, Locators.BossName);
            var bossActive = await SafeText(detailBox, Locators.HR_ACTIVE_TIME);// bossInfo[1];

            // Boss公司/职位
            var bossTitleRaw = await SafeText(detailBox, Locators.BossInfoAttr);
            var bossTitleInfo = SplitBossTitle(bossTitleRaw);
            var bossCompany = bossTitleInfo[0];
            var bossJobTitle = bossTitleInfo[1];

            // 创建Job对象
            return new Job
            {
                JobName = jobName,
                Salary = jobSalary,
                JobArea = string.Join(", ", tags),
                CompanyName = bossCompany,
                // Recruiter = bossName,
                JobInfo = jobDesc,
                RecruiterActive = bossActive
            };
        }
        catch (Exception ex)
        {
            LogErrorToUI("提取岗位信息失败", ex);
            return null;
        }
    }

    private static string[] SplitBossTitle(string raw)
    {
        var parts = raw.Trim().Split(" · ");
        var company = parts[0];
        var job = parts.Length > 1 ? parts[1] : "";
        return new[] { company, job };
    }
    private static string DecodeSalary(string text)
    {
        var fontMap = new Dictionary<char, char>
        {
            [''] = '0',
            [''] = '1',
            [''] = '2',
            [''] = '3',
            [''] = '4',
            [''] = '5',
            [''] = '6',
            [''] = '7',
            [''] = '8',
            [''] = '9'
        };

        var result = new StringBuilder();
        foreach (char c in text)
        {
            result.Append(fontMap.GetValueOrDefault(c, c));
        }
        return result.ToString();
    }



    /// <summary>
    /// 内部投递实现
    /// </summary>
    protected virtual async Task<ApplyResult> ApplyJobInternalAsync(Job job, string message, CancellationToken cancellationToken)
    {
        var sendStarted = false;
        try
        {
            var page = PlaywrightUtil.GetPageObject();

            // 1. 查找"查看更多信息"按钮
            var moreInfoBtn = page.Locator(Locators.MoreJobBtn);
            if (await moreInfoBtn.CountAsync() == 0)
            {
                return ApplyResult.CreateFailure("未找到查看更多信息按钮");
            }

            // 获取详情页链接
            var href = await moreInfoBtn.First.GetAttributeAsync("href");
            if (string.IsNullOrEmpty(href) || !href.StartsWith("/job_detail/"))
            {
                return ApplyResult.CreateFailure("未获取到岗位详情链接");
            }

            var detailUrl = HomeUrl + href;

            // 2. 新开详情页
            var detailPage = await page.Context.NewPageAsync();
            await detailPage.GotoAsync(detailUrl);
            await Task.Delay(1000);



            // 3. AI智能判断岗位是否合适
            string finalMessage = message;
            if (_bossConfig.EnableAI)
            {
                var aiResult = await EvaluateJobAsync(job,
                    string.Join(",", _bossConfig.Keywords),
                    _bossConfig.SayHi,
                    string.Join(",", _appConfig.FilterKeywords),
                    cancellationToken);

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

                if (!string.IsNullOrWhiteSpace(aiResult.Greeting))
                    finalMessage = aiResult.Greeting;
            }
            else
            {
                finalMessage = _bossConfig.SayHi.Replace("\r\n", "").Replace("\n", "");
            }



            // 4. 查找"立即沟通"按钮
            var chatBtn = detailPage.Locator(Locators.ChatBtn);
            bool foundChatBtn = false;
            for (int i = 0; i < 5; i++)
            {
                if (await chatBtn.CountAsync() > 0)
                {
                    var text = await chatBtn.First.TextContentAsync();
                    if (text != null && text.Contains("立即沟通"))
                    {
                        foundChatBtn = true;
                        break;
                    }
                }
                await Task.Delay(1000);
            }

            if (!foundChatBtn)
            {
                await detailPage.CloseAsync();
                return ApplyResult.CreateFailure("未找到立即沟通按钮");
            }

            await chatBtn.First.ClickAsync();
            await Task.Delay(1000);

            // 5. 等待聊天输入框
            var inputLocator = detailPage.Locator(Locators.ChatInput);
            bool inputReady = false;
            for (int i = 0; i < 10; i++)
            {
                if (await inputLocator.CountAsync() > 0 && await inputLocator.First.IsVisibleAsync())
                {
                    inputReady = true;
                    break;
                }
                await Task.Delay(1000);
            }

            if (!inputReady)
            {
                await detailPage.CloseAsync();
                return ApplyResult.CreateFailure("聊天输入框未出现");
            }










            // 6. 输入打招呼语
            var input = inputLocator.First;
            await input.ClickAsync();

            var tagName = await input.EvaluateAsync<string>("el => el.tagName.toLowerCase()");
            if (tagName == "textarea")
            {
                await input.FillAsync(finalMessage);
            }
            else
            {
                await input.EvaluateAsync("(el, msg) => el.innerText = msg", finalMessage);
            }

            // 7. 点击发送按钮
            var sendBtn = detailPage.Locator(Locators.SendBtn);
            if (await sendBtn.CountAsync() > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sendStarted = true;
                await sendBtn.First.ClickAsync();
                await Task.Delay(1000);

                LogToUI($"投递完成 | 岗位：{job.JobName} | 招呼语：{finalMessage}");
                // await MarkJobAsAppliedAsync(job);
                await detailPage.CloseAsync();
                return ApplyResult.CreateSuccess($"投递成功，招呼语：{finalMessage}");
            }
            else
            {
                await detailPage.CloseAsync();
                return ApplyResult.CreateFailure("未找到发送按钮");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogErrorToUI($"投递简历时发生错误: {job.JobName}", ex);
            return new ApplyResult { Message = $"沟通异常: {ex.Message}", RequiresVerification = sendStarted };
        }
    }





    // 辅助方法 - 从boss.cs中提取
    private async Task<string> SafeText(ILocator root, string selector)
    {
        var node = root.Locator(selector);
        try
        {
            if (await node.CountAsync() > 0)
            {
                var text = await node.InnerTextAsync();
                return text?.Trim() ?? "";
            }
        }
        catch (Exception)
        {
            // ignore
        }
        return "";
    }

    private async Task<List<string>> SafeAllText(ILocator root, string selector)
    {
        try
        {
            return (await root.Locator(selector).AllInnerTextsAsync()).ToList();
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    /// <summary>
    /// 构建搜索URL - 私有辅助方法
    /// </summary>
    private string BuildSearchUrl(string keyword, string cityCode)
    {
        var cityCodeNum = CityIndustryUtils.GetCityCode(cityCode).ToString();
        LogToUI($"城市 '{cityCode}' 转换为代码: {cityCodeNum}");

        var url = BaseSearchUrl + $"city={cityCodeNum}";

        if (!string.IsNullOrEmpty(_bossConfig.Salary))
        {
            url += $"&salary={Uri.EscapeDataString(_bossConfig.Salary)}";
        }

        if (_bossConfig.Experience != null && _bossConfig.Experience.Count > 0)
        {
            url += $"&experience={Uri.EscapeDataString(string.Join(",", _bossConfig.Experience))}";
        }

        var encodedKeyword = Uri.EscapeDataString(keyword);
        url += "&query=" + encodedKeyword;

        return url;
    }



    /// <summary>
    /// 搜索职位并返回职位列表定位器
    /// </summary>
    private async Task<ILocator?> SearchJobListAsync(SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var page = PlaywrightUtil.GetPageObject();
        if (cancellationToken.IsCancellationRequested)
        {
            return null;

        }
        string keyword = criteria.Keywords[0];
        try
        {
            string cityCode = CityIndustryUtils.GetCityCode(criteria.Cities[0]).ToString();
            LogToUI($"搜索职位: {criteria.Keywords[0]} 在 {cityCode}");
            var searchUrl = BuildSearchUrl(criteria.Keywords[0], criteria.Cities[0]);
            LogToUI($"搜索地址: {searchUrl}");
            await page.GotoAsync(searchUrl);
            await Task.Delay(3000); // 等待页面加载
            // 滚动加载所有岗位卡片 -
            int lastCount = -1;
            while (true)
            {
                // 滑动到底部
                await page.EvaluateAsync("window.scrollTo(0, document.body.scrollHeight);");
                await Task.Delay(1000); // 使用await替代Sleep

                // 获取所有卡片数
                var cards = page.Locator(Locators.JobCard);
                int currentCount = await cards.CountAsync();

                // 判断是否继续滑动
                if (currentCount == lastCount)
                {
                    break; // 没有新内容，跳出循环
                }
                lastCount = currentCount;
            }

            LogToUI($"【{keyword}】岗位已全部加载，总数: {lastCount}");

            // 回到页面顶部
            await page.EvaluateAsync("window.scrollTo(0, 0);");
            await Task.Delay(1000);

            // 返回职位列表容器
            var jobListLocator = page.Locator(Locators.JobListContainer);
            if (await jobListLocator.CountAsync() > 0)
            {
                LogToUI($"找到Boss直聘职位列表容器，共 {lastCount} 个职位");
                return jobListLocator;
            }
        }
        catch (Exception ex)
        {
            LogErrorToUI($"搜索关键词 {keyword} 时发生异常", ex);
        }



        LogToUI("未找到Boss直聘职位列表");
        return null;
    }

    private static readonly Random _random = new Random();
    /// <summary>
    /// 异步版本的随机暂停
    /// </summary>
    public static async Task PauseAsync(int minMilliseconds = 500, int maxMilliseconds = 2000)
    {
        int delay = _random.Next(minMilliseconds, maxMilliseconds);
        await Task.Delay(delay);
    }


    /// <summary>
    /// 解析职位列表并投递 - 采用boss.cs的逐个点击查看详情方式
    /// </summary>
    private async Task<List<Job>> ParseAndApplyJobsAsync(ILocator jobListLocator, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var appliedJobs = new List<Job>();
        var page = PlaywrightUtil.GetPageObject();

        try
        {
            // 获取所有职位卡片
            var jobCards = page.Locator(Locators.JobCard);
            int count = await jobCards.CountAsync();
            LogToUI($"Boss直聘找到 {count} 个职位卡片");


            for (int i = 0; i < count; i++)
            {
                if (cancellationToken.IsCancellationRequested) break;

                await PauseAsync();//随机短暂停顿，模拟人类行为
                try
                {
                    // 重新获取卡片，避免元素过期
                    jobCards = page.Locator(Locators.JobCard);
                    await jobCards.Nth(i).ClickAsync();
                    await Task.Delay(1000);

                    // 等待详情内容加载
                    try
                    {
                        await page.WaitForSelectorAsync(Locators.JobDetailBox, new PageWaitForSelectorOptions { Timeout = 4000 });
                    }
                    catch (TimeoutException)
                    {
                        LogToUI($"第 {i + 1} 个职位详情加载超时，跳过");
                        continue;
                    }

                    var detailBox = page.Locator(Locators.JobDetailBox);

                    // 提取岗位信息 - 使用boss.cs的ExtractJobInfo方法
                    var job = await ExtractJobInfo(detailBox);
                    if (job == null)
                    {
                        LogToUI($"Boss直聘第 {i + 1} 个职位卡片解析结果为空");
                        continue;
                    }

                    LogToUI($"Boss直聘成功解析职位 {i + 1}: {job.JobName} - {job.CompanyName}");

                    // 检查黑名单
                    if (IsJobInBlacklist(job).Result)
                    {
                        LogToUI($"跳过黑名单职位: {job.CompanyName} - {job.JobName}");
                        continue;
                    }
                    if (IsFilteredByKeywords(job))
                    {
                        LogToUI($"跳过过滤关键词: {job.CompanyName} - {job.JobName}");
                        continue;

                    }
                    if (IsJobViewedByNameAsync(job).Result)
                    {
                        LogToUI($"跳过浏览过并不合适的岗位: {job.CompanyName} - {job.JobName}");
                        continue;

                    }




                    // 检查HR活跃状态（DeadStatus）
                    if (_bossConfig.DeadStatus != null && _bossConfig.DeadStatus.Count > 0)
                    {
                        var hrActiveStatus = job.RecruiterActive;
                        if (!string.IsNullOrEmpty(hrActiveStatus) &&
                            _bossConfig.DeadStatus.Any(status => hrActiveStatus.Contains(status)))
                        {
                            LogToUI($"跳过不活跃HR: {job.Recruiter} ({hrActiveStatus})");
                            continue;
                        }
                    }

                    // 检查是否已投递
                    if (IsJobAlreadyApplied(job).Result)
                    {
                        LogToUI($"跳过已投递职位: {job.CompanyName} - {job.JobName}");
                        continue;
                    }

                    // 投递职位 - 使用boss.cs的投递方式
                    var applyResult = await ApplyJobAsync(job, criteria.DefaultGreeting, cancellationToken);
                    StopBatchIfRequired(applyResult);
                    if (applyResult.Success)
                    {
                        await MarkJobAsAppliedAsync(job);
                        LogToUI($"成功投递: {job.CompanyName} - {job.JobName}");
                        appliedJobs.Add(job);
                        if (appliedJobs.Count >= criteria.MaxApplyCount)
                        {
                            //达到最大投递数，停止投递
                            break;
                        }
                    }
                    else
                    {
                       
                        LogToUI($"投递失败: {job.CompanyName} - {job.JobName}, 原因: {applyResult.Message}");
                    }

                    // 投递间隔
                    await SafeDelayAsync(_bossConfig.WaitTime, cancellationToken);
                }
                catch (Exception ex) when (ex is not (JobMatchStoppedException or SubmissionUncertainException) && !cancellationToken.IsCancellationRequested)
                {
                    LogWarningToUI($"Boss直聘处理第 {i + 1} 个职位卡片失败", ex);
                }
            }
        }
        catch (Exception ex) when (ex is not (JobMatchStoppedException or SubmissionUncertainException) && !cancellationToken.IsCancellationRequested)
        {
            LogErrorToUI("Boss直聘解析和投递过程中发生错误", ex);
        }

        return appliedJobs;
    }

}
