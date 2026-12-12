using JobsManage.Exceptions;
using JobsManage.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Net;
using System.Net.Http;

namespace JobsManage.Services;

/// <summary>
/// 统一异常处理器
/// </summary>
public class ExceptionHandler
{
    private readonly ILogger<ExceptionHandler> _logger;

    public ExceptionHandler(ILogger<ExceptionHandler> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 处理异常并返回适当的结果
    /// </summary>
    public JobSearchResult HandleException(Exception exception, string platformName, DateTime startTime)
    {
        var result = new JobSearchResult
        {
            Platform = platformName,
            Success = false,
            StartTime = startTime,
            EndTime = DateTime.Now,
            AppliedJobs = new List<Job>(),
            TotalCount = 0
        };

        switch (exception)
        {
            case JobPlatformException jpEx:
                result.ErrorMessage = jpEx.Message;
                LogJobPlatformException(jpEx);
                break;

            case OperationCanceledException:
                result.ErrorMessage = "操作被取消";
                _logger.LogInformation("平台 {Platform} 操作被用户取消", platformName);
                break;

            case TimeoutException:
                result.ErrorMessage = "操作超时";
                _logger.LogWarning("平台 {Platform} 操作超时", platformName);
                break;

            case HttpRequestException httpEx:
                result.ErrorMessage = $"网络请求失败: {httpEx.Message}";
                _logger.LogError(httpEx, "平台 {Platform} 网络请求失败", platformName);
                break;

            case PlaywrightException pwEx:
                result.ErrorMessage = $"浏览器操作失败: {pwEx.Message}";
                _logger.LogError(pwEx, "平台 {Platform} 浏览器操作失败", platformName);
                break;

            case UnauthorizedAccessException:
                result.ErrorMessage = "访问被拒绝，可能需要重新登录";
                _logger.LogWarning("平台 {Platform} 访问被拒绝", platformName);
                break;

            case ArgumentException argEx:
                result.ErrorMessage = $"参数错误: {argEx.Message}";
                _logger.LogError(argEx, "平台 {Platform} 参数错误", platformName);
                break;

            case InvalidOperationException invOpEx:
                result.ErrorMessage = $"操作无效: {invOpEx.Message}";
                _logger.LogError(invOpEx, "平台 {Platform} 操作无效", platformName);
                break;

            default:
                result.ErrorMessage = $"未知错误: {exception.Message}";
                _logger.LogError(exception, "平台 {Platform} 发生未知错误", platformName);
                break;
        }

        return result;
    }

    /// <summary>
    /// 处理投递异常并返回投递结果
    /// </summary>
    public ApplyResult HandleApplyException(Exception exception, string platformName, Job job)
    {
        switch (exception)
        {
            case JobPlatformException jpEx:
                LogJobPlatformException(jpEx);
                return ApplyResult.CreateFailure(jpEx.Message, jpEx.Category == ErrorCategory.RateLimitError);

            case OperationCanceledException:
                _logger.LogInformation("职位投递被取消: {Company} - {Job}", job.CompanyName, job.JobName);
                return ApplyResult.CreateFailure("投递被取消");

            case TimeoutException:
                _logger.LogWarning("职位投递超时: {Company} - {Job}", job.CompanyName, job.JobName);
                return ApplyResult.CreateFailure("投递超时");

            case PlaywrightException pwEx:
                _logger.LogError(pwEx, "投递职位时浏览器操作失败: {Company} - {Job}", job.CompanyName, job.JobName);
                return ApplyResult.CreateFailure($"浏览器操作失败: {pwEx.Message}");

            default:
                _logger.LogError(exception, "投递职位时发生未知错误: {Company} - {Job}", job.CompanyName, job.JobName);
                return ApplyResult.CreateFailure($"投递失败: {exception.Message}");
        }
    }

    /// <summary>
    /// 判断异常是否可以重试
    /// </summary>
    public bool IsRetryableException(Exception exception)
    {
        return exception switch
        {
            JobPlatformException jpEx => jpEx.IsRetryable,
            HttpRequestException => true,
            TimeoutException => true,
            PlaywrightException pwEx when IsRetryablePlaywrightException(pwEx) => true,
            OperationCanceledException => false,
            _ => false
        };
    }

    /// <summary>
    /// 获取重试延迟时间
    /// </summary>
    public TimeSpan GetRetryDelay(Exception exception, int retryAttempt)
    {
        var baseDelay = exception switch
        {
            RateLimitException rlEx => rlEx.RetryAfter,
            NetworkException => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)), // 指数退避
            HttpRequestException => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)),
            TimeoutException => TimeSpan.FromSeconds(5 * retryAttempt),
            _ => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt))
        };

        // 限制最大延迟时间
        return baseDelay > TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : baseDelay;
    }

    /// <summary>
    /// 包装异常执行
    /// </summary>
    public async Task<T> ExecuteWithExceptionHandlingAsync<T>(
        Func<Task<T>> operation,
        string platformName,
        string operationName,
        T defaultValue)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "平台 {Platform} 执行 {Operation} 时发生异常", platformName, operationName);
            return defaultValue;
        }
    }

    /// <summary>
    /// 包装异常执行（无返回值）
    /// </summary>
    public async Task ExecuteWithExceptionHandlingAsync(
        Func<Task> operation,
        string platformName,
        string operationName)
    {
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "平台 {Platform} 执行 {Operation} 时发生异常", platformName, operationName);
        }
    }

    /// <summary>
    /// 创建标准化的异常
    /// </summary>
    public JobPlatformException CreateStandardException(
        string platformName,
        Exception originalException,
        string operation)
    {
        return originalException switch
        {
            HttpRequestException httpEx => JobPlatformExceptionFactory.CreateNetworkException(platformName, operation, httpEx),
            WebException webEx => JobPlatformExceptionFactory.CreateNetworkException(platformName, operation, webEx),
            TimeoutException => new NetworkException(platformName, $"操作超时: {operation}", originalException),
            UnauthorizedAccessException => JobPlatformExceptionFactory.CreateAuthenticationException(platformName, $"访问被拒绝: {operation}"),
            PlaywrightException pwEx when pwEx.Message.Contains("Timeout") => new NetworkException(platformName, $"页面加载超时: {operation}", pwEx),
            PlaywrightException pwEx => new ParsingException(platformName, $"页面操作失败: {operation} - {pwEx.Message}", null, pwEx),
            _ => new JobPlatformException(platformName, ErrorCategory.UnknownError, "UNKNOWN_ERROR", $"未知错误: {operation} - {originalException.Message}", false, originalException)
        };
    }

    private void LogJobPlatformException(JobPlatformException exception)
    {
        var logLevel = exception.Category switch
        {
            ErrorCategory.NetworkError => LogLevel.Warning,
            ErrorCategory.AuthenticationError => LogLevel.Warning,
            ErrorCategory.RateLimitError => LogLevel.Information,
            ErrorCategory.ValidationError => LogLevel.Warning,
            ErrorCategory.ParsingError => LogLevel.Error,
            ErrorCategory.ConfigurationError => LogLevel.Error,
            ErrorCategory.BusinessLogicError => LogLevel.Information,
            _ => LogLevel.Error
        };

        _logger.Log(logLevel, exception, "平台异常: {Platform} - {Category} - {ErrorCode}: {Message}",
            exception.PlatformName, exception.Category, exception.ErrorCode, exception.Message);
    }

    private bool IsRetryablePlaywrightException(PlaywrightException exception)
    {
        var message = exception.Message.ToLower();
        return message.Contains("timeout") ||
               message.Contains("network") ||
               message.Contains("connection") ||
               message.Contains("disconnected");
    }
}