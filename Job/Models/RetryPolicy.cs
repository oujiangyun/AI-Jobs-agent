using System.Net.Http;

namespace JobsManage.Models;

/// <summary>
/// 重试策略配置
/// </summary>
public class RetryPolicy
{
    /// <summary>
    /// 最大重试次数
    /// </summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>
    /// 初始延迟时间
    /// </summary>
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// 最大延迟时间
    /// </summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 退避倍数
    /// </summary>
    public double BackoffMultiplier { get; set; } = 2.0;

    /// <summary>
    /// 平台执行超时时间
    /// </summary>
    public TimeSpan PlatformTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// 计算指定重试次数的延迟时间
    /// </summary>
    public TimeSpan CalculateDelay(int retryAttempt)
    {
        var delay = TimeSpan.FromMilliseconds(InitialDelay.TotalMilliseconds * Math.Pow(BackoffMultiplier, retryAttempt));
        return delay > MaxDelay ? MaxDelay : delay;
    }

    /// <summary>
    /// 是否启用自适应重试
    /// </summary>
    public bool EnableAdaptiveRetry { get; set; } = true;

    /// <summary>
    /// 是否启用恢复策略
    /// </summary>
    public bool EnableRecoveryStrategy { get; set; } = true;

    /// <summary>
    /// 判断异常是否可以重试
    /// </summary>
    public bool ShouldRetry(Exception exception, int currentAttempt)
    {
        if (currentAttempt >= MaxRetries)
            return false;

        // 可重试的异常类型
        return exception is HttpRequestException ||
               exception is TaskCanceledException ||
               exception is TimeoutException ||
               (exception is InvalidOperationException && exception.Message.Contains("网络")) ||
               (exception is Exception && exception.Message.Contains("连接"));
    }

    /// <summary>
    /// 创建默认的重试策略
    /// </summary>
    public static RetryPolicy CreateDefault()
    {
        return new RetryPolicy();
    }

    /// <summary>
    /// 创建保守的重试策略（较少重试）
    /// </summary>
    public static RetryPolicy CreateConservative()
    {
        return new RetryPolicy
        {
            MaxRetries = 2,
            InitialDelay = TimeSpan.FromSeconds(2),
            MaxDelay = TimeSpan.FromSeconds(15),
            BackoffMultiplier = 1.5,
            PlatformTimeout = TimeSpan.FromMinutes(15)
        };
    }

    /// <summary>
    /// 创建激进的重试策略（更多重试）
    /// </summary>
    public static RetryPolicy CreateAggressive()
    {
        return new RetryPolicy
        {
            MaxRetries = 5,
            InitialDelay = TimeSpan.FromSeconds(1),
            MaxDelay = TimeSpan.FromMinutes(2),
            BackoffMultiplier = 2.5,
            PlatformTimeout = TimeSpan.FromMinutes(45)
        };
    }
}