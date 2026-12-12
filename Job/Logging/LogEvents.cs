using Microsoft.Extensions.Logging;

namespace JobsManage.Logging;

/// <summary>
/// 结构化日志事件定义
/// </summary>
public static class LogEvents
{
    // 平台生命周期事件 (1000-1099)
    public static readonly EventId PlatformStarted = new(1001, "PlatformStarted");
    public static readonly EventId PlatformCompleted = new(1002, "PlatformCompleted");
    public static readonly EventId PlatformStopped = new(1003, "PlatformStopped");
    public static readonly EventId PlatformTimeout = new(1004, "PlatformTimeout");

    // 登录相关事件 (1100-1199)
    public static readonly EventId LoginStarted = new(1101, "LoginStarted");
    public static readonly EventId LoginCompleted = new(1102, "LoginCompleted");
    public static readonly EventId LoginFailed = new(1103, "LoginFailed");
    public static readonly EventId LoginRequired = new(1104, "LoginRequired");
    public static readonly EventId CookieLoaded = new(1105, "CookieLoaded");
    public static readonly EventId CookieSaved = new(1106, "CookieSaved");

    // 职位搜索事件 (1200-1299)
    public static readonly EventId JobSearchStarted = new(1201, "JobSearchStarted");
    public static readonly EventId JobSearchCompleted = new(1202, "JobSearchCompleted");
    public static readonly EventId JobFound = new(1203, "JobFound");
    public static readonly EventId JobFiltered = new(1204, "JobFiltered");
    public static readonly EventId JobSkipped = new(1205, "JobSkipped");

    // 职位投递事件 (1300-1399)
    public static readonly EventId JobApplyStarted = new(1301, "JobApplyStarted");
    public static readonly EventId JobApplyCompleted = new(1302, "JobApplyCompleted");
    public static readonly EventId JobApplyFailed = new(1303, "JobApplyFailed");
    public static readonly EventId JobApplySkipped = new(1304, "JobApplySkipped");
    public static readonly EventId JobApplyLimitReached = new(1305, "JobApplyLimitReached");

    // AI相关事件 (1400-1499)
    public static readonly EventId AICheckStarted = new(1401, "AICheckStarted");
    public static readonly EventId AICheckCompleted = new(1402, "AICheckCompleted");
    public static readonly EventId AICheckFailed = new(1403, "AICheckFailed");
    public static readonly EventId AIGreetingGenerated = new(1404, "AIGreetingGenerated");
    public static readonly EventId AIJobFiltered = new(1405, "AIJobFiltered");

    // 配置相关事件 (1500-1599)
    public static readonly EventId ConfigLoaded = new(1501, "ConfigLoaded");
    public static readonly EventId ConfigSaved = new(1502, "ConfigSaved");
    public static readonly EventId ConfigValidated = new(1503, "ConfigValidated");
    public static readonly EventId ConfigMigrated = new(1504, "ConfigMigrated");
    public static readonly EventId ConfigChanged = new(1505, "ConfigChanged");

    // 数据管理事件 (1600-1699)
    public static readonly EventId DataLoaded = new(1601, "DataLoaded");
    public static readonly EventId DataSaved = new(1602, "DataSaved");
    public static readonly EventId DataMigrated = new(1603, "DataMigrated");
    public static readonly EventId BlacklistUpdated = new(1604, "BlacklistUpdated");
    public static readonly EventId AppliedJobsUpdated = new(1605, "AppliedJobsUpdated");

    // 错误和异常事件 (2000-2999)
    public static readonly EventId PlatformError = new(2001, "PlatformError");
    public static readonly EventId NetworkError = new(2002, "NetworkError");
    public static readonly EventId AuthenticationError = new(2003, "AuthenticationError");
    public static readonly EventId RateLimitError = new(2004, "RateLimitError");
    public static readonly EventId ParsingError = new(2005, "ParsingError");
    public static readonly EventId ConfigurationError = new(2006, "ConfigurationError");
    public static readonly EventId BusinessLogicError = new(2007, "BusinessLogicError");

    // 重试相关事件 (2100-2199)
    public static readonly EventId RetryStarted = new(2101, "RetryStarted");
    public static readonly EventId RetryCompleted = new(2102, "RetryCompleted");
    public static readonly EventId RetryFailed = new(2103, "RetryFailed");
    public static readonly EventId RecoveryStarted = new(2104, "RecoveryStarted");
    public static readonly EventId RecoveryCompleted = new(2105, "RecoveryCompleted");

    // 性能相关事件 (3000-3099)
    public static readonly EventId PerformanceMetric = new(3001, "PerformanceMetric");
    public static readonly EventId SlowOperation = new(3002, "SlowOperation");
    public static readonly EventId MemoryUsage = new(3003, "MemoryUsage");

    // 统计相关事件 (3100-3199)
    public static readonly EventId DailyStatistics = new(3101, "DailyStatistics");
    public static readonly EventId PlatformStatistics = new(3102, "PlatformStatistics");
    public static readonly EventId SummaryReport = new(3103, "SummaryReport");
}

/// <summary>
/// 结构化日志扩展方法
/// </summary>
public static class LoggerExtensions
{
    // 平台生命周期日志
    public static void LogPlatformStarted(this ILogger logger, string platformName, Dictionary<string, object>? config = null)
    {
        logger.LogInformation(LogEvents.PlatformStarted, 
            "平台 {Platform} 开始运行，配置: {@Config}", platformName, config);
    }

    public static void LogPlatformCompleted(this ILogger logger, string platformName, int jobCount, TimeSpan duration)
    {
        logger.LogInformation(LogEvents.PlatformCompleted,
            "平台 {Platform} 运行完成，投递 {JobCount} 个职位，耗时 {Duration}ms",
            platformName, jobCount, duration.TotalMilliseconds);
    }

    public static void LogPlatformStopped(this ILogger logger, string platformName, string reason)
    {
        logger.LogInformation(LogEvents.PlatformStopped,
            "平台 {Platform} 已停止，原因: {Reason}", platformName, reason);
    }

    // 登录相关日志
    public static void LogLoginStarted(this ILogger logger, string platformName)
    {
        logger.LogInformation(LogEvents.LoginStarted, "平台 {Platform} 开始登录", platformName);
    }

    public static void LogLoginCompleted(this ILogger logger, string platformName, bool usedCookie)
    {
        logger.LogInformation(LogEvents.LoginCompleted,
            "平台 {Platform} 登录成功，使用Cookie: {UsedCookie}", platformName, usedCookie);
    }

    public static void LogLoginFailed(this ILogger logger, string platformName, Exception exception)
    {
        logger.LogError(LogEvents.LoginFailed, exception,
            "平台 {Platform} 登录失败", platformName);
    }

    // 职位相关日志
    public static void LogJobFound(this ILogger logger, string platformName, string company, string jobTitle, string salary)
    {
        logger.LogInformation(LogEvents.JobFound,
            "平台 {Platform} 发现职位: {Company} - {JobTitle} - {Salary}",
            platformName, company, jobTitle, salary);
    }

    public static void LogJobApplyCompleted(this ILogger logger, string platformName, string company, string jobTitle, bool success, string? message = null)
    {
        if (success)
        {
            logger.LogInformation(LogEvents.JobApplyCompleted,
                "平台 {Platform} 投递成功: {Company} - {JobTitle}",
                platformName, company, jobTitle);
        }
        else
        {
            logger.LogWarning(LogEvents.JobApplyFailed,
                "平台 {Platform} 投递失败: {Company} - {JobTitle}，原因: {Message}",
                platformName, company, jobTitle, message);
        }
    }

    public static void LogJobFiltered(this ILogger logger, string platformName, string company, string jobTitle, string reason)
    {
        logger.LogInformation(LogEvents.JobFiltered,
            "平台 {Platform} 职位被过滤: {Company} - {JobTitle}，原因: {Reason}",
            platformName, company, jobTitle, reason);
    }

    // AI相关日志
    public static void LogAICheckCompleted(this ILogger logger, string platformName, string jobTitle, bool passed, string? aiMessage = null)
    {
        logger.LogInformation(LogEvents.AICheckCompleted,
            "平台 {Platform} AI检查完成: {JobTitle}，通过: {Passed}，消息: {AIMessage}",
            platformName, jobTitle, passed, aiMessage);
    }

    public static void LogAICheckFailed(this ILogger logger, string platformName, string jobTitle, Exception exception)
    {
        logger.LogWarning(LogEvents.AICheckFailed, exception,
            "平台 {Platform} AI检查失败: {JobTitle}", platformName, jobTitle);
    }

    // 配置相关日志
    public static void LogConfigLoaded(this ILogger logger, string configPath, bool isValid, int warningCount = 0)
    {
        logger.LogInformation(LogEvents.ConfigLoaded,
            "配置加载完成: {ConfigPath}，有效: {IsValid}，警告数: {WarningCount}",
            configPath, isValid, warningCount);
    }

    public static void LogConfigMigrated(this ILogger logger, string configPath, string fromVersion, string toVersion)
    {
        logger.LogInformation(LogEvents.ConfigMigrated,
            "配置迁移完成: {ConfigPath}，从版本 {FromVersion} 到 {ToVersion}",
            configPath, fromVersion, toVersion);
    }

    // 数据管理日志
    public static void LogDataLoaded(this ILogger logger, string platformName, int blackCompanies, int blackJobs, int appliedJobs)
    {
        logger.LogInformation(LogEvents.DataLoaded,
            "平台 {Platform} 数据加载完成 - 黑名单公司: {BlackCompanies}, 黑名单职位: {BlackJobs}, 已投递: {AppliedJobs}",
            platformName, blackCompanies, blackJobs, appliedJobs);
    }

    public static void LogDataSaved(this ILogger logger, string platformName, int totalRecords)
    {
        logger.LogInformation(LogEvents.DataSaved,
            "平台 {Platform} 数据保存完成，总记录数: {TotalRecords}",
            platformName, totalRecords);
    }

    // 重试相关日志
    public static void LogRetryStarted(this ILogger logger, string platformName, string operation, int attempt, TimeSpan delay)
    {
        logger.LogWarning(LogEvents.RetryStarted,
            "平台 {Platform} 开始重试操作 {Operation}，第 {Attempt} 次尝试，延迟 {Delay}ms",
            platformName, operation, attempt, delay.TotalMilliseconds);
    }

    public static void LogRecoveryCompleted(this ILogger logger, string platformName, string recoveryType)
    {
        logger.LogInformation(LogEvents.RecoveryCompleted,
            "平台 {Platform} 恢复策略执行完成: {RecoveryType}",
            platformName, recoveryType);
    }

    // 性能相关日志
    public static void LogSlowOperation(this ILogger logger, string platformName, string operation, TimeSpan duration, TimeSpan threshold)
    {
        logger.LogWarning(LogEvents.SlowOperation,
            "平台 {Platform} 慢操作检测: {Operation}，耗时 {Duration}ms，阈值 {Threshold}ms",
            platformName, operation, duration.TotalMilliseconds, threshold.TotalMilliseconds);
    }

    public static void LogPerformanceMetric(this ILogger logger, string platformName, string metric, double value, string unit = "")
    {
        logger.LogInformation(LogEvents.PerformanceMetric,
            "平台 {Platform} 性能指标: {Metric} = {Value} {Unit}",
            platformName, metric, value, unit);
    }

    // 统计相关日志
    public static void LogPlatformStatistics(this ILogger logger, string platformName, Dictionary<string, object> statistics)
    {
        logger.LogInformation(LogEvents.PlatformStatistics,
            "平台 {Platform} 统计信息: {@Statistics}",
            platformName, statistics);
    }

    public static void LogSummaryReport(this ILogger logger, int totalPlatforms, int successfulPlatforms, int totalJobs, TimeSpan totalDuration)
    {
        logger.LogInformation(LogEvents.SummaryReport,
            "执行汇总: 总平台 {TotalPlatforms}, 成功 {SuccessfulPlatforms}, 总投递 {TotalJobs}, 总耗时 {TotalDuration}ms",
            totalPlatforms, successfulPlatforms, totalJobs, totalDuration.TotalMilliseconds);
    }
}