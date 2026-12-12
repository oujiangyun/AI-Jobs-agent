namespace JobsManage.Exceptions;

/// <summary>
/// 招聘平台异常基类
/// </summary>
public class JobPlatformException : Exception
{
    /// <summary>
    /// 平台名称
    /// </summary>
    public string PlatformName { get; }

    /// <summary>
    /// 错误类别
    /// </summary>
    public ErrorCategory Category { get; }

    /// <summary>
    /// 错误代码
    /// </summary>
    public string ErrorCode { get; }

    /// <summary>
    /// 是否可重试
    /// </summary>
    public bool IsRetryable { get; }

    public JobPlatformException(
        string platformName,
        ErrorCategory category,
        string errorCode,
        string message,
        bool isRetryable = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        PlatformName = platformName;
        Category = category;
        ErrorCode = errorCode;
        IsRetryable = isRetryable;
    }

    public override string ToString()
    {
        return $"[{PlatformName}] {Category} ({ErrorCode}): {Message}";
    }
}

/// <summary>
/// 错误类别枚举
/// </summary>
public enum ErrorCategory
{
    /// <summary>
    /// 网络连接错误
    /// </summary>
    NetworkError,

    /// <summary>
    /// 认证失败
    /// </summary>
    AuthenticationError,

    /// <summary>
    /// 频率限制
    /// </summary>
    RateLimitError,

    /// <summary>
    /// 数据验证错误
    /// </summary>
    ValidationError,

    /// <summary>
    /// 页面解析错误
    /// </summary>
    ParsingError,

    /// <summary>
    /// 配置错误
    /// </summary>
    ConfigurationError,

    /// <summary>
    /// 业务逻辑错误
    /// </summary>
    BusinessLogicError,

    /// <summary>
    /// 未知错误
    /// </summary>
    UnknownError
}

/// <summary>
/// 网络相关异常
/// </summary>
public class NetworkException : JobPlatformException
{
    public NetworkException(string platformName, string message, Exception? innerException = null)
        : base(platformName, ErrorCategory.NetworkError, "NETWORK_ERROR", message, true, innerException)
    {
    }
}

/// <summary>
/// 认证相关异常
/// </summary>
public class AuthenticationException : JobPlatformException
{
    public AuthenticationException(string platformName, string message, Exception? innerException = null)
        : base(platformName, ErrorCategory.AuthenticationError, "AUTH_ERROR", message, true, innerException)
    {
    }
}

/// <summary>
/// 频率限制异常
/// </summary>
public class RateLimitException : JobPlatformException
{
    public TimeSpan RetryAfter { get; }

    public RateLimitException(string platformName, string message, TimeSpan retryAfter, Exception? innerException = null)
        : base(platformName, ErrorCategory.RateLimitError, "RATE_LIMIT", message, true, innerException)
    {
        RetryAfter = retryAfter;
    }
}

/// <summary>
/// 页面解析异常
/// </summary>
public class ParsingException : JobPlatformException
{
    public string? ElementSelector { get; }

    public ParsingException(string platformName, string message, string? elementSelector = null, Exception? innerException = null)
        : base(platformName, ErrorCategory.ParsingError, "PARSING_ERROR", message, false, innerException)
    {
        ElementSelector = elementSelector;
    }
}

/// <summary>
/// 配置异常
/// </summary>
public class ConfigurationException : JobPlatformException
{
    public string? ConfigKey { get; }

    public ConfigurationException(string platformName, string message, string? configKey = null, Exception? innerException = null)
        : base(platformName, ErrorCategory.ConfigurationError, "CONFIG_ERROR", message, false, innerException)
    {
        ConfigKey = configKey;
    }
}

/// <summary>
/// 业务逻辑异常
/// </summary>
public class BusinessLogicException : JobPlatformException
{
    public BusinessLogicException(string platformName, string message, string errorCode = "BUSINESS_ERROR", bool isRetryable = false, Exception? innerException = null)
        : base(platformName, ErrorCategory.BusinessLogicError, errorCode, message, isRetryable, innerException)
    {
    }
}

/// <summary>
/// 异常工厂类
/// </summary>
public static class JobPlatformExceptionFactory
{
    public static NetworkException CreateNetworkException(string platformName, string operation, Exception innerException)
    {
        return new NetworkException(platformName, $"网络操作失败: {operation}", innerException);
    }

    public static AuthenticationException CreateAuthenticationException(string platformName, string reason)
    {
        return new AuthenticationException(platformName, $"认证失败: {reason}");
    }

    public static RateLimitException CreateRateLimitException(string platformName, TimeSpan retryAfter)
    {
        return new RateLimitException(platformName, $"请求频率过高，请在 {retryAfter.TotalMinutes:F1} 分钟后重试", retryAfter);
    }

    public static ParsingException CreateParsingException(string platformName, string elementSelector, string operation)
    {
        return new ParsingException(platformName, $"页面解析失败: 无法找到元素 '{elementSelector}' 进行 {operation}", elementSelector);
    }

    public static ConfigurationException CreateConfigurationException(string platformName, string configKey, string issue)
    {
        return new ConfigurationException(platformName, $"配置错误: {configKey} - {issue}", configKey);
    }

    public static BusinessLogicException CreateJobLimitException(string platformName)
    {
        return new BusinessLogicException(platformName, "今日投递已达上限", "JOB_LIMIT_REACHED");
    }

    public static BusinessLogicException CreateJobBlacklistException(string platformName, string jobTitle, string company)
    {
        return new BusinessLogicException(platformName, $"职位在黑名单中: {company} - {jobTitle}", "JOB_BLACKLISTED");
    }
}