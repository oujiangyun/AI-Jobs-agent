using JobsManage.AI;
using JobsManage.Interfaces;
using JobsManage.Models;
using JobsManage.Services;
using JobsManage.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;

namespace JobsManage.Platforms;

/// <summary>
/// 招聘平台服务基类
/// 提供通用功能和模板方法模式
/// </summary>
public abstract class BaseJobPlatformService : IJobPlatformService, IDisposable
{
    protected readonly HttpClient _httpClient;
    protected readonly ILogger _logger;
    protected readonly CSharpAIService _aiService;
    protected readonly PlaywrightUtil _playwrightUtil;
    protected readonly DataManager? _dataManager;
    protected readonly RetryService? _retryService;

    protected HashSet<string> _blackCompanies = new();
    protected HashSet<string> _blackRecruiters = new();
    protected HashSet<string> _blackJobs = new();
    protected Dictionary<string, AppliedJobEntry> _appliedJobs = new();
    protected Dictionary<string, ViewedJobEntry> _viewedJobs = new();
    protected List<Job> _resultList = new();
    protected long _platformId = 0;

    protected DateTime _startDate;
    protected bool _isRunning = false;
    protected bool _isLimit = false;
    protected CancellationTokenSource? _cancellationTokenSource;

    // 当前搜索条件（用于基类级别的过滤判断）
    protected SearchCriteria? _currentCriteria;

    // 抽象属性 - 由子类实现
    public abstract string PlatformName { get; }
    protected abstract string LoginUrl { get; }
    protected abstract string BaseSearchUrl { get; }
    protected abstract string DataFileName { get; }
    protected abstract string CookieFileName { get; }
    private readonly Action<string>? _uiLogAction;
    protected BaseJobPlatformService(
        HttpClient httpClient,
        ILogger logger,
        CSharpAIService aiService,
        Action<string>? uiLogAction,
        DataManager? dataManager = null,
        RetryService? retryService = null)
    {
        _httpClient = httpClient;
        _logger = logger;
        _aiService = aiService;
        _playwrightUtil = new PlaywrightUtil();
        _dataManager = dataManager;
        _retryService = retryService;
        _uiLogAction = uiLogAction;
        InitializeDataFiles();
    }

    /// <summary>
    /// 运行自动化任务 - 模板方法
    /// </summary>
    public virtual async Task<JobSearchResult> RunAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("开始运行{Platform}自动化...", PlatformName);
        _startDate = DateTime.Now;
        var runCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cancellationTokenSource = runCancellationTokenSource;
        var runToken = runCancellationTokenSource.Token;
        int _maxPage = 99; // 默认最大页数，可由子类根据需要调整
        var result = new JobSearchResult
        {
            Platform = PlatformName,
            StartTime = _startDate
        };
        result.AppliedJobs = new List<Job>();
        try
        {
            _isRunning = true;
            _resultList.Clear();

            // 模板方法步骤
            LogToUI("正在读取岗位记录...");
            await LoadDataAsync();
            runToken.ThrowIfCancellationRequested();
            DisplayConfigInfo();
            LogToUI("正在检查并启动浏览器...");
            await InitializeBrowserAsync();
            runToken.ThrowIfCancellationRequested();
            LogToUI("浏览器已启动，正在检查平台登录状态...");
            if (!await LoginAsync())
                throw new InvalidOperationException($"{PlatformName} 登录状态检查失败，请重新登录后再运行。");
            runToken.ThrowIfCancellationRequested();

            var criteria = GetSearchCriteria();
            // 将当前查询条件保存到基类字段，供基类通用过滤逻辑使用
            _currentCriteria = criteria;

            // 3. 搜索职位列表
            _logger.LogInformation("开始搜索职位列表...");


            int jobsCount = 0;






            List<Job> jobs = await DoWork(criteria, runToken);


            result.AppliedJobs.AddRange(jobs);

            result.TotalCount = jobs.Count;
            result.Success = true;
            result.EndTime = DateTime.Now;
            _logger.LogInformation("{Platform}自动化运行完成，共投递{Count}个职位", PlatformName, jobsCount);
        }
        catch (JobMatchStoppedException ex)
        {
            LogWarningToUI($"岗位匹配已停止（{ex.Match.Status}）：{ex.Match.Reason}");
            result.Success = false;
            result.StopReason = ex.Match.Status;
            result.ErrorMessage = ex.Match.Reason;
            result.AppliedJobs = _resultList.ToList();
            result.TotalCount = result.AppliedJobs.Count;
            result.EndTime = DateTime.Now;
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("{Platform}自动化被取消", PlatformName);
            result.Success = false;
            result.ErrorMessage = "操作被取消";
            result.AppliedJobs = _resultList.ToList();
            result.TotalCount = result.AppliedJobs.Count;
            result.EndTime = DateTime.Now;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Platform}自动化运行出错", PlatformName);
            result.Success = false;
            result.ErrorMessage = ex.Message;
            result.EndTime = DateTime.Now;
        }
        finally
        {
            _isRunning = false;
            if (ReferenceEquals(_cancellationTokenSource, runCancellationTokenSource))
                _cancellationTokenSource = null;
            runCancellationTokenSource.Dispose();
        }

        return result;
    }




    /// <summary>
    /// 记录日志到控制台和UI
    /// </summary>
    public virtual void LogToUI(string message)
    {
        _logger.LogInformation(message);
        _uiLogAction?.Invoke($"[{PlatformName}] {message}");
    }

    /// <summary>
    /// 记录警告到控制台和UI
    /// </summary>
    public virtual void LogWarningToUI(string message, Exception? ex = null)
    {
        if (ex != null)
        {
            _logger.LogWarning(ex, message);
            _uiLogAction?.Invoke($"[{PlatformName}] ⚠️ {message} - {ex.Message}");
        }
        else
        {
            _logger.LogWarning(message);
            _uiLogAction?.Invoke($"[{PlatformName}] ⚠️ {message}");
        }
    }

    /// <summary>
    /// 记录错误到控制台和UI
    /// </summary>
    public virtual void LogErrorToUI(string message, Exception? ex = null)
    {
        if (ex != null)
        {
            _logger.LogError(ex, message);
            _uiLogAction?.Invoke($"[{PlatformName}] ❌ {message} - {ex.Message}");
        }
        else
        {
            _logger.LogError(message);
            _uiLogAction?.Invoke($"[{PlatformName}] ❌ {message}");
        }
    }


    /// <summary>
    /// 登录平台
    /// </summary>
    public virtual async Task<bool> LoginAsync()
    {
        if (_retryService != null)
        {
            // 使用 RetryService 进行智能重试
            var retryPolicy = _retryService.CreateAdaptiveRetryPolicy(PlatformName);

            try
            {
                var cancellationToken = _cancellationTokenSource?.Token ?? CancellationToken.None;
                return await _retryService.ExecuteWithRetryAsync(
                    async () => await LoginInternalAsync(),
                    retryPolicy,
                    "登录",
                    PlatformName,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (_cancellationTokenSource?.IsCancellationRequested == true)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Platform}登录最终失败", PlatformName);
                return false;
            }
        }
        else
        {
            // 回退到原始实现
            return await LoginInternalAsync();
        }
    }

    /// <summary>
    /// 内部登录实现
    /// </summary>
    protected virtual async Task<bool> LoginInternalAsync()
    {
        var cancellationToken = _cancellationTokenSource?.Token ?? CancellationToken.None;
        try
        {
            _logger.LogInformation("正在登录{Platform}...", PlatformName);

            var page = PlaywrightUtil.GetPageObject();
            cancellationToken.ThrowIfCancellationRequested();
            await page.GotoAsync(LoginUrl).WaitAsync(cancellationToken);

            // 尝试加载已保存的Cookie
            var cookieFilePath = GetCookieFilePath();
            if (PlaywrightUtil.IsCookieValid(cookieFilePath))
            {
                await PlaywrightUtil.LoadCookies(cookieFilePath);
                await page.ReloadAsync().WaitAsync(cancellationToken);
                await Task.Delay(1000, cancellationToken);
            }

            // 检查是否需要登录
            if (await IsLoginRequiredAsync())
            {
                _logger.LogInformation("需要登录，开始扫码登录...");
                await ScanLoginAsync(cancellationToken);
            }

            _logger.LogInformation("{Platform}登录成功", PlatformName);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Platform}登录失败", PlatformName);
            return false;
        }
    }

    /// <summary>
    /// 停止运行
    /// </summary>
    public virtual void Stop()
    {
        _logger.LogInformation("正在停止{Platform}自动化...", PlatformName);
        _isRunning = false;
        _cancellationTokenSource?.Cancel();
        PlaywrightUtil.Close();
        _logger.LogInformation("{Platform}自动化已停止", PlatformName);
    }

    // 接口方法 - 由子类实现
    public abstract Task<bool> IsLoginRequiredAsync();
    public abstract Task<List<Job>> SearchJobsAsync(SearchCriteria criteria);

    //// 提供默认实现，子类可以重写
    //public virtual Task<ApplyResult> ApplyJobAsync(IPage detailPage, string message)
    //{
    //    return Task.FromResult(new ApplyResult());
    //}

    // 抽象方法 - 由子类实现
    protected abstract Task ScanLoginAsync(CancellationToken cancellationToken);
    protected abstract SearchCriteria GetSearchCriteria();
    protected abstract void DisplayConfigInfo();

    /// <summary>
    /// 搜索职位并返回职位列表定位器（子类实现具体逻辑）
    /// </summary>


    /// <summary>
    /// 执行具体工作（子类实现具体逻辑）
    /// </summary>
    /// <returns></returns>
    protected abstract Task<List<Job>> DoWork(SearchCriteria criteria, CancellationToken cancellationToken);

    /// <summary>
    /// 解析职位列表并投递（子类实现具体解析逻辑）
    /// </summary>
   // protected abstract Task<List<Job>> ParseAndApplyJobsAsync(ILocator jobListLocator, SearchCriteria criteria, CancellationToken cancellationToken);

    /// <summary>
    /// 通用的职位卡片获取方法
    /// </summary>
    protected virtual async Task<IReadOnlyList<ILocator>> GetJobCardsAsync(ILocator jobListLocator, string selector)
    {

        try
        {

            var jobCards = jobListLocator.Locator(selector);
            var count = await jobCards.CountAsync();
            if (count > 0)
            {
                _logger.LogInformation("找到 {Count} 个职位卡片，使用选择器: {Selector}", count, selector);
                return await jobCards.AllAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("职位卡片选择器 {Selector} 失败: {Error}", selector, ex.Message);
        }


        _logger.LogWarning("未找到任何职位卡片");
        return Array.Empty<ILocator>();
    }

    /// <summary>
    /// 通用的文本提取方法
    /// </summary>
    protected virtual async Task<string> ExtractTextAsync(ILocator element, string[] possibleSelectors, string fieldName)
    {
        foreach (var selector in possibleSelectors)
        {
            try
            {
                var locator = element.Locator(selector);
                if (await locator.CountAsync() > 0)
                {
                    var text = await locator.First.TextContentAsync();
                    if (!string.IsNullOrEmpty(text))
                    {
                        _logger.LogDebug("提取{Field}: {Text}, 使用选择器: {Selector}", fieldName, text.Trim(), selector);
                        return text.Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug("{Field}选择器 {Selector} 失败: {Error}", fieldName, selector, ex.Message);
            }
        }

        _logger.LogDebug("未找到{Field}信息", fieldName);
        return string.Empty;
    }

    /// <summary>
    /// 通用的链接提取方法
    /// </summary>
    protected virtual async Task<string> ExtractLinkAsync(ILocator element, string[] possibleSelectors, string fieldName)
    {
        foreach (var selector in possibleSelectors)
        {
            try
            {
                var locator = element.Locator(selector);
                if (await locator.CountAsync() > 0)
                {
                    var href = await locator.First.GetAttributeAsync("href");
                    if (!string.IsNullOrEmpty(href))
                    {
                        // 如果是相对链接，转换为绝对链接
                        var fullUrl = href.StartsWith("http") ? href : BaseSearchUrl.Split('?')[0].TrimEnd('/') + href;
                        _logger.LogDebug("提取{Field}: {Url}, 使用选择器: {Selector}", fieldName, fullUrl, selector);
                        return fullUrl;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug("{Field}选择器 {Selector} 失败: {Error}", fieldName, selector, ex.Message);
            }
        }

        _logger.LogDebug("未找到{Field}链接", fieldName);
        return string.Empty;
    }



    // 通用方法实现
    protected virtual async Task InitializeBrowserAsync()
    {
        LogToUI("正在检查 Chromium 浏览器...");
        await PlaywrightUtil.InstallPlaywrightBrowsers();
        await PlaywrightUtil.InitAsync();
        LogToUI("Playwright 浏览器已启动。");
    }

    protected virtual void InitializeDataFiles()
    {
        try
        {
            var dataDir = "Data";
            if (!Directory.Exists(dataDir))
            {
                Directory.CreateDirectory(dataDir);
            }

            // 初始化数据文件
            var dataFilePath = GetDataFilePath();
            if (!File.Exists(dataFilePath))
            {
                var initialData = new
                {
                    BlackCompanies = new List<string>(),
                    BlackRecruiters = new List<string>(),
                    BlackJobs = new List<string>(),
                    AppliedJobs = new List<string>()
                };

                var json = JsonSerializer.Serialize(initialData, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(dataFilePath, json);
                _logger.LogInformation("创建{Platform}数据文件: {DataPath}", PlatformName, dataFilePath);
            }

            // 初始化Cookie文件
            var cookieFilePath = GetCookieFilePath();
            if (!File.Exists(cookieFilePath))
            {
                File.WriteAllText(cookieFilePath, "[]");
                _logger.LogInformation("创建{Platform}Cookie文件: {CookiePath}", PlatformName, cookieFilePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "初始化{Platform}数据文件时发生异常", PlatformName);
        }
    }

    protected virtual async Task LoadDataAsync()
    {
        try
        {
            var data = await _dataManager.LoadPlatformDataAsync(PlatformName);

            _blackCompanies = new HashSet<string>(data.BlackCompanies);
            _blackRecruiters = new HashSet<string>(data.BlackRecruiters);
            _blackJobs = new HashSet<string>(data.BlackJobs);

            // 加载完整的 AppliedJobEntry 列表并转换为字典（key 为 "公司名|职位名"）
            _appliedJobs = data.AppliedJobs.ToDictionary(
                entry => $"{entry.CompanyName}|{entry.JobName}",
                entry => entry);

            // 加载 ViewedJobEntry 列表并转换为字典（key 为 "公司名|职位名"）
            _viewedJobs = data.ViewedJobs.ToDictionary(
                entry => $"{entry.CompanyName}|{entry.JobName}",
                entry => entry);

            // 缓存平台 ID（从第一个条目获取，如果没有则为 0）
            _platformId = data.AppliedJobs.FirstOrDefault()?.PlatformId ??
                         data.ViewedJobs.FirstOrDefault()?.PlatformId ?? 0;

            _logger.LogInformation("{Platform}数据加载成功 - 黑名单公司: {CompanyCount}, 黑名单HR: {RecruiterCount}, 黑名单职位: {JobCount}, 已投递职位: {AppliedCount}, 已浏览职位: {ViewedCount}",
                PlatformName, _blackCompanies.Count, _blackRecruiters.Count, _blackJobs.Count, _appliedJobs.Count, _viewedJobs.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "读取{Platform}数据文件失败", PlatformName);
        }
    }



    protected virtual async Task<bool> IsJobInBlacklist(Job job)
    {
        return await _dataManager.IsJobInBlacklist(PlatformName, job.CompanyName);
    }


    /// <summary>
    /// 检查职位是否已浏览
    /// </summary>
    /// <param name="platformName"></param>
    /// <param name="companyName"></param>
    /// <param name="jobName"></param>
    /// <returns></returns>
    protected virtual async Task<bool> IsJobViewedByNameAsync(Job job)
    {

        return await _dataManager.IsJobViewedByNameAsync(PlatformName, job.CompanyName, job.JobName);

    }















    /// <summary>
    /// 标记职位为已浏览不合适并立即保存
    /// </summary>
    /// <param name="job">职位信息</param>
    /// <param name="reason">不合适原因</param>
    protected virtual async Task MarkJobAsViewedAsync(Job job, string reason = "")
    {
        var jobKey = $"{job.CompanyName}|{job.JobName}";

        var entry = new ViewedJobEntry
        {
            PlatformId =0,//platFormId,  // 在 LoadDataAsync 中已设置
            CompanyName = job.CompanyName,
            JobName = job.JobName,
            JobUrl = job.Href,  // Job 类使用 Href 属性
            Reason = reason,
            ViewedAt = DateTime.Now
        };

        _viewedJobs[jobKey] = entry;

        _logger.LogInformation("标记职位为已浏览不合适：【{CompanyName}】-【{JobName}】, 原因: {Reason}",
            job.CompanyName, job.JobName, string.IsNullOrEmpty(reason) ? "未指定" : reason);

        // 立即保存到数据库
        await SaveViewedJobImmediatelyAsync(entry);
    }

    /// <summary>
    /// 立即保存已投递职位到数据库
    /// </summary>
    /// <param name="entry">已投递职位记录</param>
    protected virtual async Task SaveAppliedJobImmediatelyAsync(AppliedJobEntry entry)
    {
        try
        {
            await _dataManager.SaveAppliedJobAsync(PlatformName, entry);
            _logger.LogDebug("已投递职位已保存: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存已投递职位失败: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
            // 不抛出异常，避免中断投递流程
        }
    }

    /// <summary>
    /// 立即保存已浏览不合适职位到数据库
    /// </summary>
    /// <param name="entry">已浏览职位记录</param>
    protected virtual async Task SaveViewedJobImmediatelyAsync(ViewedJobEntry entry)
    {
        try
        {
            await _dataManager.SaveViewedJobAsync(PlatformName, entry);
            _logger.LogDebug("已浏览不合适职位已保存: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存已浏览不合适职位失败: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
            // 不抛出异常，避免中断投递流程
        }
    }

    /// <summary>
    /// 检查是否已投递该职位
    /// </summary>
    /// <param name="job"></param>
    /// <returns></returns>
    protected virtual async Task<bool> IsJobAlreadyApplied(Job job)
    {
        return await _dataManager.IsJobAppliedByNameAsync(PlatformName, job.CompanyName, job.JobName);
    }

    /// <summary>
    /// 标记职位为已投递并立即保存
    /// </summary>
    /// <param name="job">职位信息</param>
    protected virtual async Task MarkJobAsAppliedAsync(Job job)
    {
        var jobKey = $"{job.CompanyName}|{job.JobName}";

        var entry = new AppliedJobEntry
        {
            PlatformId = _platformId,  // 在 LoadDataAsync 中已设置
            CompanyName = job.CompanyName,
            JobName = job.JobName,
            JobUrl = job.Href,  // Job 类使用 Href 属性
            Salary = job.Salary,
            Location = job.JobArea,  // Job 类使用 JobArea 属性
            RecruiterName = job.Recruiter,
           
            AppliedAt = DateTime.Now
        };

        _appliedJobs[jobKey] = entry;
        _resultList.Add(job);

        // 立即保存到数据库
        await SaveAppliedJobImmediatelyAsync(entry);
    }


    /// <summary>
    /// 检查岗位是否包含过滤词

    /// </summary>
    /// <param name="job"></param>
    /// <param name="filterKeywords"></param>
    /// <returns></returns>
    protected virtual bool IsFilterKeywords(Job job, string[] filterKeywords)
    {
        if (filterKeywords == null || job?.JobName == null)
            return false;

        return filterKeywords.Any(keyword =>
            !string.IsNullOrWhiteSpace(keyword) &&
            job.JobName.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase));
    }






    protected virtual string GetDataFilePath()
    {
        return Path.Combine("Data", DataFileName);
    }

    protected virtual string GetCookieFilePath()
    {
        return Path.Combine("Data", CookieFileName);
    }

    // 辅助方法
    protected async Task<string> SafeText(ILocator root, string selector)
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

    protected async Task<List<string>> SafeAllText(ILocator root, string selector)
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
    /// 检查是否应该停止执行（取消或达到限制）
    /// </summary>
    protected virtual bool ShouldStop(CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested || _isLimit;
    }

    /// <summary>
    /// 通用的重试包装方法 - 用于包装需要重试的操作
    /// </summary>
    /// <typeparam name="T">返回值类型</typeparam>
    /// <param name="operation">要执行的操作</param>
    /// <param name="operationName">操作名称（用于日志）</param>
    /// <returns>操作结果</returns>
    protected virtual async Task<T> ExecuteWithRetryAsync<T>(
        Func<Task<T>> operation,
        string operationName)
    {
        if (_retryService != null)
        {
            // 使用 RetryService 进行智能重试
            var retryPolicy = _retryService.CreateAdaptiveRetryPolicy(PlatformName);

            try
            {
                return await _retryService.ExecuteWithRetryAsync(
                    operation,
                    retryPolicy,
                    operationName,
                    PlatformName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Platform} {Operation} 最终失败", PlatformName, operationName);
                throw;
            }
        }
        else
        {
            // 如果没有 RetryService，直接执行
            return await operation();
        }
    }

    /// <summary>
    /// 通用的重试包装方法（ApplyResult 专用版本）
    /// </summary>
    /// <param name="operation">要执行的操作</param>
    /// <param name="operationName">操作名称（用于日志）</param>
    /// <param name="jobInfo">职位信息（用于错误消息）</param>
    /// <returns>投递结果</returns>
    protected static void StopBatchIfRequired(ApplyResult result)
    {
        if (result.JobMatch is { StopsBatch: true } match)
            throw new JobMatchStoppedException(match);
    }

    protected sealed class JobMatchStoppedException(JobMatchResult match) : Exception(match.Reason)
    {
        public JobMatchResult Match { get; } = match;
    }

    protected virtual async Task<ApplyResult> ExecuteApplyWithRetryAsync(
        Func<Task<ApplyResult>> operation,
        string operationName,
        string jobInfo = "",
        CancellationToken cancellationToken = default)
    {
        if (_retryService != null)
        {
            // 使用 RetryService 进行智能重试
            var retryPolicy = _retryService.CreateAdaptiveRetryPolicy(PlatformName);

            try
            {
                return await _retryService.ExecuteWithRetryAsync(
                    operation,
                    retryPolicy,
                    operationName,
                    PlatformName,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var errorMsg = string.IsNullOrEmpty(jobInfo)
                    ? $"{operationName}最终失败: {ex.Message}"
                    : $"{operationName}最终失败 ({jobInfo}): {ex.Message}";

                LogErrorToUI(errorMsg, ex);
                return ApplyResult.CreateFailure(errorMsg);
            }
        }
        else
        {
            // 如果没有 RetryService，直接执行并捕获异常
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return await operation();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var errorMsg = string.IsNullOrEmpty(jobInfo)
                    ? $"{operationName}失败: {ex.Message}"
                    : $"{operationName}失败 ({jobInfo}): {ex.Message}";

                _logger.LogError(ex, errorMsg);
                return ApplyResult.CreateFailure(errorMsg);
            }
        }
    }

    /// <summary>
    /// 安全地等待指定时间，支持取消
    /// </summary>
    protected virtual async Task SafeDelayAsync(int seconds, CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // 取消操作是正常的，不需要记录错误
            throw;
        }
    }

    /// <summary>
    /// 创建搜索条件的通用方法
    /// </summary>
    protected virtual SearchCriteria CreateSearchCriteria(List<string> keywords, List<string> cities, string salary, bool enableAI, string defaultGreeting)
    {
        return new SearchCriteria
        {
            Keywords = keywords,
            Cities = cities,
            SalaryRange = salary,
            EnableAI = enableAI,
            DefaultGreeting = defaultGreeting
        };
    }

    /// <summary>
    /// 记录投递统计信息
    /// </summary>
    protected virtual void LogJobStatistics()
    {
        _logger.LogInformation("{Platform}投递统计 - 总投递: {TotalCount}, 黑名单公司: {BlackCompanyCount}, 黑名单职位: {BlackJobCount}",
            PlatformName, _resultList.Count, _blackCompanies.Count, _blackJobs.Count);
    }

    public virtual void Dispose()
    {
        Stop();
        _playwrightUtil?.Dispose();
        _cancellationTokenSource?.Dispose();
    }

    /// <summary>
    /// 基类统一实现：检查职位名是否匹配过滤关键词（来自 SearchCriteria.FilterKeywords 或 null）
    /// 若匹配则记录日志并返回 true（表示应跳过）
    /// 注意：基类只负责判断与日志，页面相关的 Close/BringToFront/continue 等由子类在解析循环中执行
    /// </summary>
    /// <param name="job">职位信息</param>
    /// <returns>若应跳过返回 true，否则 false</returns>
    protected virtual bool IsFilteredByKeywords(Job job)
    {
        try
        {
            var filters = _currentCriteria?.FilterKeywords;
            if (filters == null || filters.Count == 0) return false;

            if (filters.Any(k => !string.IsNullOrWhiteSpace(k) &&
                                 !string.IsNullOrEmpty(job?.JobName) &&
                                 job.JobName.Contains(k.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogInformation("跳过过滤关键词职位：【{CompanyName}】-【{JobName}】", job.CompanyName, job.JobName);
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "判断过滤关键词时发生异常");
        }

        return false;
    }
}
