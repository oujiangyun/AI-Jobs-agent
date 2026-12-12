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
    private readonly Job51Config _job51Config;
    private readonly AppConfig _appConfig;
    private int _maxPage = 50;
    private int _currentPage = 1;
    private readonly Action<string>? _uiLogAction;
    private const string _Platform = "job51";
    // 页面元素选择器
    private static class Locators
    {
        // 登录相关
        public const string LoginStatus = ".user-info";
        public const string UserName = ".name-span";
        public const string PassIcon = "i[contains(@class, 'passIcon')]";
        public const string OnlineResume = "a:has-text('在线简历')";

        // 搜索页面相关
        public const string JobCard = "div.ss";

        public const string Checkbox = "div.ick";
        public const string SubmitButton = "button.p_but:has-text('立即投递')";
        public const string PageInput = "#jump_page";
        public const string JumpPageButton = "#app > div > div.post > div > div > div.j_result > div > div:nth-child(2) > div > div.bottom-page > div > div > span.jumpPage";


        public const string ApplyButton = "a.but_sq";

        // 投递结果相关
        public const string SuccessContent = "div.successContent";
        public const string CloseIcon = "[class*='van-icon van-icon-cross van-popup__close-icon van-popup__close-icon--top-right']";
        public const string SeparateApplyDialog = "div.el-dialog__body span";
        public const string SeparateApplyCloseButton = "#app > div > div.post > div > div > div.j_result > div > div:nth-child(2) > div > div:nth-child(2) > div:nth-child(2) > div > div.el-dialog__header > button > i";

        // 验证相关
        public const string VerifyTitle = "p.waf-nc-title";


       





    }

    public Job51Service(
        HttpClient httpClient,
        ILogger<Job51Service> logger,
        CSharpAIService aiService,
        AppConfig config,
        Action<string> uiLogAction,
        DataManager? dataManager = null) : base(httpClient, logger, aiService, uiLogAction, dataManager)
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
            var loginElement = page.Locator(Locators.LoginStatus);
            if (await loginElement.CountAsync() > 0)
            {
                var text = await loginElement.First.InnerTextAsync();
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
            await page.WaitForSelectorAsync(Locators.OnlineResume).WaitAsync(cancellationToken);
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
                    WaitUntil = WaitUntilState.NetworkIdle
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
                    WaitUntil = WaitUntilState.NetworkIdle
                });
            }
            catch (TimeoutException ex)
            {
                LogErrorToUI($"页面导航超时，重试一次: {ex.Message}");
                await page.ReloadAsync();
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000,
                    WaitUntil = WaitUntilState.NetworkIdle
                });
            }
            await NavigateToPage(page, pageNum, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded).WaitAsync(cancellationToken);//页面加载完成

            //选择最新 
            if (pageNum == 1)
            {
                //在第一次搜索时选择最新排序
                var latestSort = page.Locator("[event-type='16']");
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
        catch (Exception ex)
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


                // 点击职位卡片（会在新标签页打开详情页）
                await jobListLocator.Nth(i).Locator(".jname").ClickAsync();
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken); // 等待新标签页打开
                                         // 获取所有标签页并切换到新打开的详情页
                var context = page.Context;
                var pages = context.Pages;
                var detailPage = pages.Last();

                // 等待详情页加载完成
                await detailPage.WaitForLoadStateAsync(LoadState.DOMContentLoaded).WaitAsync(cancellationToken);

                try
                {

                    var job = await GetJobDetailInfo(detailPage);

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
                catch (Exception ex) when (ex is not JobMatchStoppedException)
                {
                    _logger.LogWarning(ex, "前程无忧解析第 {Index} 个职位卡片失败", i + 1);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not JobMatchStoppedException)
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
            var job = new Job();

            // 职位名称
            job.JobName = await detailPage.Locator("h1").InnerTextAsync();


            // 公司名称
            job.CompanyName = await detailPage.Locator("a.com_name p").InnerTextAsync();

            //薪资
            job.Salary = await detailPage.Locator("div.cn>strong").InnerTextAsync();

            //岗位信息
            job.JobInfo = await detailPage.Locator("div.bmsg.job_msg.inbox").InnerTextAsync();


            job.Recruiter = await detailPage.Locator("span.at").First.InnerTextAsync();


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
                var searchUrl = GetSearchUrl() + "&keyword=" + keyword;
                // 添加页面状态检查和重试机制
            try
            {
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000, // 30秒超时
                    WaitUntil = WaitUntilState.NetworkIdle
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
                    WaitUntil = WaitUntilState.NetworkIdle
                });
            }
            catch (TimeoutException ex)
            {
                LogErrorToUI($"页面导航超时，重试一次: {ex.Message}");
                await page.ReloadAsync();
                await page.GotoAsync(searchUrl, new PageGotoOptions 
                { 
                    Timeout = 30000,
                    WaitUntil = WaitUntilState.NetworkIdle
                });
            }
                var selectors = SearchSelectors.Load(_Platform);
                var fields = selectors.GetProperty("fields");
                await page.WaitForSelectorAsync(selectors.GetProperty("resultItem").GetString()!, new PageWaitForSelectorOptions { Timeout = 10000 });

                var titles = page.Locator(fields.GetProperty("title")[0].GetString()!);
                var companies = page.Locator(fields.GetProperty("company")[0].GetString()!);

                var titleCount = await titles.CountAsync();
                var companyCount = await companies.CountAsync();

                int maxCount = Math.Min(Math.Min(titleCount, companyCount), 10); // 限制搜索结果数量

                for (int i = 0; i < maxCount; i++)
                {
                    try
                    {
                        var title = await titles.Nth(i).InnerTextAsync();
                        var company = await companies.Nth(i).InnerTextAsync();

                        var jobInfo = new Job
                        {
                            JobName = title,
                            CompanyName = company,
                            Recruiter = "前程无忧",
                            JobArea = _job51Config.JobArea
                        };

                        jobs.Add(jobInfo);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "获取第{Index}个职位信息时发生异常", i);
                    }
                }
            }
        }
        catch (Exception ex)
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
        // 使用基类的通用重试方法
        return await ExecuteApplyWithRetryAsync(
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

        try
        {
            //判断是否符合AI筛选
            if (criteria.EnableAI)
            {
                string filter = string.Join(",", _appConfig.FilterKeywords);
                string keywords = string.Join(" ", criteria.Keywords);
                var aiResult = await _aiService.CheckJobAsync(keywords, job.JobName, job.JobInfo, "", filter, cancellationToken);
                if (aiResult.Status != JobMatchStatus.Matched)
                {
                    if (aiResult.Status == JobMatchStatus.NotMatched)
                        await MarkJobAsViewedAsync(job, aiResult.Reason);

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


            // 查找投递按钮
            var applyButton = detailPage.Locator(Locators.ApplyButton);
            if (await applyButton.CountAsync() > 0)
            {
                // 记录当前标签页数量
                var context = detailPage.Context;
                var initialPages = context.Pages.Count;

                await applyButton.First.ClickAsync();
              

                // 检查是否打开了新页面
                var currentPages = context.Pages;

                // 切换到新打开的页面
                var resultPage = currentPages.Last();
                await resultPage.BringToFrontAsync();
                await resultPage.WaitForLoadStateAsync(LoadState.DOMContentLoaded, new PageWaitForLoadStateOptions { Timeout = 5000 });

                // 检查新页面中的投递结果
                var applyResultElement = resultPage.Url;

                if (applyResultElement != null)
                {
                    if (applyResultElement.Contains("applysuccess"))
                    {
                        result.Success = true;
                        result.Message = "投递成功";

                     
                        // 关闭结果页面
                        await resultPage.CloseAsync();


                    }
                    //// 检查是否有投递限制
                    //var limitIndicators = new[] { "达到上限", "今日投递已达上限", "投递限制" };
                    //if (resultText != null && limitIndicators.Any(indicator => resultText.Contains(indicator)))
                    //{
                    //    result.Message = "投递限制：今日投递已达上限";
                    //    _isLimit = true;
                    //}
                    //else
                    //{
                    //    result.Message = $"投递状态未知，结果文本: {resultText?.Substring(0, Math.Min(100, resultText.Length))}...";
                    //}

                    //// 关闭结果页面
                    //await resultPage.CloseAsync();
                    //await detailPage.BringToFrontAsync();

                }
                else
                {
                    result.Message = "未找到投递结果元素";
                    await detailPage.CloseAsync();
                    // 关闭结果页面
                    await resultPage.CloseAsync();

                }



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
            result.Message = $"投递异常: {ex.Message}";
            _logger.LogError(ex, "投递职位时发生异常");
        }


        return ApplyResult.CreateSuccess();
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
            try
            {
                var pageInput = page.Locator(Locators.PageInput);
                await pageInput.ClickAsync();
                await SafeDelayAsync(5, cancellationToken);
                await pageInput.ClearAsync();
                await pageInput.FillAsync(pageNum.ToString());

                var jumpButton = page.Locator(Locators.JumpPageButton);
                await jumpButton.ClickAsync();

                // 滚动到顶部
                await page.EvaluateAsync("window.scrollTo(0, 0);");
                _logger.LogInformation("第 {PageNum} 页", pageNum);
                break;
            }
            catch (Exception e)
            {
                _logger.LogError(e, "页面跳转异常...");
                await SafeDelayAsync(1, cancellationToken);
                await FindAnomaly(page);
                await page.ReloadAsync();
            }
        }
    }

  

    private async Task FindAnomaly(IPage page)
    {
        try
        {
            var verifyTitle = page.Locator(Locators.VerifyTitle);
            if (await verifyTitle.CountAsync() > 0)
            {
                var text = await verifyTitle.First.InnerTextAsync();
                if (text != null && text.Contains("验证"))
                {
                    _logger.LogError("出现访问验证了！程序退出...");
                    await PrintResult();
                    PlaywrightUtil.Close();
                }
            }
        }
        catch (Exception)
        {
            _logger.LogInformation("未出现访问验证，继续运行...");
        }
    }

 

    private async Task PrintResult()
    {
        var message = $"前程无忧投递完成，共投递{_resultList.Count}个简历，用时{DateTime.Now - _startDate}";
        _logger.LogInformation(message);
        _resultList.Clear();
        PlaywrightUtil.Close();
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
