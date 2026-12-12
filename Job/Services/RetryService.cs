using JobsManage.Exceptions;
using JobsManage.Models;
using Microsoft.Extensions.Logging;
using System.IO;

namespace JobsManage.Services;

/// <summary>
/// 重试服务
/// 提供智能重试和恢复策略
/// </summary>
public class RetryService
{
    private readonly ILogger<RetryService> _logger;
    private readonly ExceptionHandler _exceptionHandler;

    public RetryService(ILogger<RetryService> logger, ExceptionHandler exceptionHandler)
    {
        _logger = logger;
        _exceptionHandler = exceptionHandler;
    }

    /// <summary>
    /// 执行带重试的操作
    /// </summary>
    public async Task<T> ExecuteWithRetryAsync<T>(
        Func<Task<T>> operation,
        RetryPolicy retryPolicy,
        string operationName,
        string platformName,
        CancellationToken cancellationToken = default)
    {
        var attempt = 0;
        Exception? lastException = null;

        while (attempt <= retryPolicy.MaxRetries)
        {
            try
            {
                if (attempt > 0)
                {
                    _logger.LogInformation("平台 {Platform} 重试操作 {Operation}，第 {Attempt} 次尝试",
                        platformName, operationName, attempt);
                }

                return await operation();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("平台 {Platform} 操作 {Operation} 被取消", platformName, operationName);
                throw;
            }
            catch (Exception ex)
            {
                lastException = ex;
                attempt++;

                if (!_exceptionHandler.IsRetryableException(ex) || attempt > retryPolicy.MaxRetries)
                {
                    _logger.LogError(ex, "平台 {Platform} 操作 {Operation} 最终失败，尝试次数: {Attempts}",
                        platformName, operationName, attempt);
                    throw;
                }

                var delay = _exceptionHandler.GetRetryDelay(ex, attempt - 1);
                _logger.LogWarning(ex, "平台 {Platform} 操作 {Operation} 失败，{Delay}ms 后进行第 {NextAttempt} 次重试",
                    platformName, operationName, delay.TotalMilliseconds, attempt + 1);

                try
                {
                    await Task.Delay(delay, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    _logger.LogInformation("平台 {Platform} 重试延迟期间被取消", platformName);
                    throw;
                }

                // 执行恢复策略
                await ExecuteRecoveryStrategyAsync(ex, platformName, operationName);
            }
        }

        // 理论上不会到达这里
        throw lastException ?? new InvalidOperationException("重试操作失败");
    }

    /// <summary>
    /// 执行带重试的操作（无返回值）
    /// </summary>
    public async Task ExecuteWithRetryAsync(
        Func<Task> operation,
        RetryPolicy retryPolicy,
        string operationName,
        string platformName,
        CancellationToken cancellationToken = default)
    {
        await ExecuteWithRetryAsync(async () =>
        {
            await operation();
            return true; // 返回一个虚拟值
        }, retryPolicy, operationName, platformName, cancellationToken);
    }

    /// <summary>
    /// 执行恢复策略
    /// </summary>
    private async Task ExecuteRecoveryStrategyAsync(Exception exception, string platformName, string operationName)
    {
        try
        {
            switch (exception)
            {
                case AuthenticationException:
                    _logger.LogInformation("平台 {Platform} 认证失败，尝试恢复登录状态", platformName);
                    await RecoverAuthenticationAsync(platformName);
                    break;

                case NetworkException:
                    _logger.LogInformation("平台 {Platform} 网络错误，尝试恢复网络连接", platformName);
                    await RecoverNetworkAsync(platformName);
                    break;

                case RateLimitException rateLimitEx:
                    _logger.LogInformation("平台 {Platform} 触发频率限制，等待 {RetryAfter} 后恢复",
                        platformName, rateLimitEx.RetryAfter);
                    await Task.Delay(rateLimitEx.RetryAfter);
                    break;

                case ParsingException:
                    _logger.LogInformation("平台 {Platform} 页面解析失败，尝试刷新页面", platformName);
                    await RecoverPageStateAsync(platformName);
                    break;

                default:
                    _logger.LogDebug("平台 {Platform} 异常类型 {ExceptionType} 无特定恢复策略",
                        platformName, exception.GetType().Name);
                    break;
            }
        }
        catch (Exception recoveryEx)
        {
            _logger.LogWarning(recoveryEx, "平台 {Platform} 执行恢复策略时发生异常", platformName);
        }
    }

    /// <summary>
    /// 恢复认证状态
    /// </summary>
    private async Task RecoverAuthenticationAsync(string platformName)
    {
        try
        {
            // 清除可能过期的Cookie
            await ClearExpiredCookiesAsync(platformName);

            // 等待一段时间让系统稳定
            await Task.Delay(TimeSpan.FromSeconds(2));

            _logger.LogInformation("平台 {Platform} 认证恢复策略执行完成", platformName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "平台 {Platform} 认证恢复失败", platformName);
        }
    }

    /// <summary>
    /// 恢复网络连接
    /// </summary>
    private async Task RecoverNetworkAsync(string platformName)
    {
        try
        {
            // 等待网络稳定
            await Task.Delay(TimeSpan.FromSeconds(1));

            // 可以在这里添加网络连接检查
            _logger.LogInformation("平台 {Platform} 网络恢复策略执行完成", platformName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "平台 {Platform} 网络恢复失败", platformName);
        }
    }

    /// <summary>
    /// 恢复页面状态
    /// </summary>
    private async Task RecoverPageStateAsync(string platformName)
    {
        try
        {
            // 等待页面稳定
            await Task.Delay(TimeSpan.FromSeconds(2));

            _logger.LogInformation("平台 {Platform} 页面状态恢复策略执行完成", platformName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "平台 {Platform} 页面状态恢复失败", platformName);
        }
    }

    /// <summary>
    /// 清除过期的Cookie
    /// </summary>
    private async Task ClearExpiredCookiesAsync(string platformName)
    {
        try
        {
            var cookieFileName = platformName.ToLower() switch
            {
                "boss" or "boss直聘" => "boss_cookie.json",
                "zhilian" or "智联招聘" => "zhilian_cookie.json",
                "job51" or "前程无忧" => "job51_cookie.json",
                _ => $"{platformName.ToLower()}_cookie.json"
            };

            var cookieFilePath = Path.Combine("Data", cookieFileName);

            if (File.Exists(cookieFilePath))
            {
                // 创建备份
                var backupPath = $"{cookieFilePath}.backup.{DateTime.Now:yyyyMMdd_HHmmss}";
                File.Copy(cookieFilePath, backupPath);

                // 清空Cookie文件
                await File.WriteAllTextAsync(cookieFilePath, "[]");

                _logger.LogInformation("平台 {Platform} Cookie已清除，备份保存至: {BackupPath}", platformName, backupPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "平台 {Platform} 清除Cookie失败", platformName);
        }
    }

    /// <summary>
    /// 创建自适应重试策略
    /// </summary>
    public RetryPolicy CreateAdaptiveRetryPolicy(string platformName, Exception? lastException = null)
    {
        var basePolicy = new RetryPolicy();

        // 根据平台调整策略
        switch (platformName.ToLower())
        {
            case "boss" or "boss直聘":
                basePolicy.MaxRetries = 3;
                basePolicy.InitialDelay = TimeSpan.FromSeconds(2);
                basePolicy.PlatformTimeout = TimeSpan.FromMinutes(20);
                break;

            case "zhilian" or "智联招聘":
                basePolicy.MaxRetries = 2;
                basePolicy.InitialDelay = TimeSpan.FromSeconds(3);
                basePolicy.PlatformTimeout = TimeSpan.FromMinutes(15);
                break;

            case "job51" or "前程无忧":
                basePolicy.MaxRetries = 2;
                basePolicy.InitialDelay = TimeSpan.FromSeconds(5);
                basePolicy.PlatformTimeout = TimeSpan.FromMinutes(25);
                break;

            default:
                // 使用默认策略
                break;
        }

        // 根据异常类型调整策略
        if (lastException != null)
        {
            switch (lastException)
            {
                case RateLimitException:
                    basePolicy.MaxRetries = 1; // 频率限制通常不需要多次重试
                    basePolicy.InitialDelay = TimeSpan.FromMinutes(1);
                    break;

                case NetworkException:
                    basePolicy.MaxRetries = 5; // 网络问题可以多重试几次
                    basePolicy.BackoffMultiplier = 1.5; // 较慢的退避
                    break;

                case AuthenticationException:
                    basePolicy.MaxRetries = 2; // 认证问题重试次数适中
                    basePolicy.InitialDelay = TimeSpan.FromSeconds(5);
                    break;

                case ParsingException:
                    basePolicy.MaxRetries = 1; // 解析问题通常重试无效
                    break;
            }
        }

        return basePolicy;
    }

    /// <summary>
    /// 检查操作是否应该跳过重试
    /// </summary>
    public bool ShouldSkipRetry(Exception exception, string operationName)
    {
        // 某些操作在特定异常下不应该重试
        return exception switch
        {
            BusinessLogicException blEx when blEx.ErrorCode == "JOB_LIMIT_REACHED" => true,
            BusinessLogicException blEx when blEx.ErrorCode == "JOB_BLACKLISTED" => true,
            ConfigurationException => true,
            ArgumentException => true,
            _ => false
        };
    }

    /// <summary>
    /// 获取重试统计信息
    /// </summary>
    public RetryStatistics GetRetryStatistics(List<Exception> exceptions)
    {
        return new RetryStatistics
        {
            TotalAttempts = exceptions.Count + 1, // +1 for the initial attempt
            NetworkErrors = exceptions.OfType<NetworkException>().Count(),
            AuthenticationErrors = exceptions.OfType<AuthenticationException>().Count(),
            RateLimitErrors = exceptions.OfType<RateLimitException>().Count(),
            ParsingErrors = exceptions.OfType<ParsingException>().Count(),
            OtherErrors = exceptions.Count - exceptions.OfType<JobPlatformException>().Count()
        };
    }
}

/// <summary>
/// 重试统计信息
/// </summary>
public class RetryStatistics
{
    public int TotalAttempts { get; set; }
    public int NetworkErrors { get; set; }
    public int AuthenticationErrors { get; set; }
    public int RateLimitErrors { get; set; }
    public int ParsingErrors { get; set; }
    public int OtherErrors { get; set; }

    public override string ToString()
    {
        return $"总尝试: {TotalAttempts}, 网络错误: {NetworkErrors}, 认证错误: {AuthenticationErrors}, " +
               $"频率限制: {RateLimitErrors}, 解析错误: {ParsingErrors}, 其他错误: {OtherErrors}";
    }
}