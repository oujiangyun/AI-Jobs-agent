using JobsManage.Interfaces;
using JobsManage.Models;
using JobsManage.Platforms;
using Microsoft.Extensions.Logging;
using System.IO;

namespace JobsManage.Services;

/// <summary>
/// 招聘平台管理器
/// 统一管理所有招聘平台服务
/// </summary>
public interface IJobPlatformManager
{
    /// <summary>
    /// 运行所有启用的平台
    /// </summary>
    Task<List<JobSearchResult>> RunAllEnabledPlatformsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 运行所有启用的平台并生成汇总报告
    /// </summary>
   // Task<JobPlatformSummary> RunAllEnabledPlatformsWithSummaryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 运行指定平台
    /// </summary>
    Task<JobSearchResult> RunPlatformAsync(string platformName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 停止所有平台
    /// </summary>
    void StopAll();

    /// <summary>
    /// 获取可用平台列表
    /// </summary>
    List<string> GetAvailablePlatforms();

    /// <summary>
    /// 获取启用的平台列表
    /// </summary>
    List<string> GetEnabledPlatforms();

    /// <summary>
    /// 获取平台服务
    /// </summary>
    IJobPlatformService? GetPlatformService(string platformName);

    /// <summary>
    /// 获取平台执行统计信息
    /// </summary>
    Dictionary<string, object> GetPlatformStatistics(List<JobSearchResult> results);
}

public class JobPlatformManager : IJobPlatformManager
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<JobPlatformManager> _logger;
    private readonly Dictionary<string, Func<IJobPlatformService>> _platformFactories;
    private readonly Dictionary<string, IJobPlatformService> _activePlatforms;
    private readonly object _activePlatformsLock = new();
    private readonly RetryPolicy _retryPolicy;

    public JobPlatformManager(
        IServiceProvider serviceProvider,
        ILogger<JobPlatformManager> logger,
        RetryPolicy? retryPolicy = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _activePlatforms = new Dictionary<string, IJobPlatformService>();
        _platformFactories = InitializePlatformFactories();
        _retryPolicy = retryPolicy ?? new RetryPolicy();
    }

    public async Task<List<JobSearchResult>> RunAllEnabledPlatformsAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("开始运行所有启用的平台...");

        var results = new List<JobSearchResult>();
        var availablePlatforms = GetEnabledPlatforms();

        foreach (var platformName in availablePlatforms)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("操作被取消，停止运行剩余平台");
                break;
            }

            try
            {
                var result = await RunPlatformAsync(platformName, cancellationToken);
                results.Add(result);
                if (result.StopReason.HasValue)
                    break;

                // 平台间延迟，避免过于频繁的请求
                if (!cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("平台 {Platform} 运行被取消", platformName);
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "平台 {Platform} 运行失败", platformName);
                results.Add(new JobSearchResult
                {
                    Platform = platformName,
                    Success = false,
                    ErrorMessage = ex.Message,
                    StartTime = DateTime.Now,
                    EndTime = DateTime.Now
                });
            }
        }

        _logger.LogInformation("所有平台运行完成，总计 {Count} 个平台", results.Count);
        return results;
    }

    /// <summary>
    /// 运行所有启用的平台并生成汇总报告
    /// </summary>
    public async Task<JobPlatformSummary> RunAllEnabledPlatformsWithSummaryAsync(CancellationToken cancellationToken = default)
    {
        var startTime = DateTime.Now;
        _logger.LogInformation("开始运行所有启用的平台并生成汇总报告...");

        var results = await RunAllEnabledPlatformsAsync(cancellationToken);

        var summary = new JobPlatformSummary
        {
            StartTime = startTime,
            EndTime = DateTime.Now,
            PlatformResults = results
        };

        // 记录汇总信息
        _logger.LogInformation("=== 执行汇总 ===");
        _logger.LogInformation("总执行时长: {Duration} 分钟", summary.TotalDuration.TotalMinutes);
        _logger.LogInformation("成功平台: {Success}/{Total}", summary.SuccessfulPlatforms, results.Count);
        _logger.LogInformation("总投递职位: {Total}", summary.TotalAppliedJobs);

        // 保存汇总报告到文件
        try
        {
            var reportPath = Path.Combine("Data", $"job_summary_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            await summary.SaveReportAsync(reportPath);
            _logger.LogInformation("汇总报告已保存到: {ReportPath}", reportPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "保存汇总报告失败");
        }

        return summary;
    }

    /// <summary>
    /// 获取平台执行统计信息
    /// </summary>
    public Dictionary<string, object> GetPlatformStatistics(List<JobSearchResult> results)
    {
        return new Dictionary<string, object>
        {
            ["total_platforms"] = results.Count,
            ["successful_platforms"] = results.Count(r => r.Success),
            ["failed_platforms"] = results.Count(r => !r.Success),
            ["total_applied_jobs"] = results.Sum(r => r.TotalCount),
            ["average_duration_minutes"] = results.Where(r => r.Success).Average(r => r.Duration.TotalMinutes),
            ["platform_details"] = results.Select(r => new
            {
                platform = r.Platform,
                success = r.Success,
                job_count = r.TotalCount,
                duration_minutes = r.Duration.TotalMinutes,
                error = r.ErrorMessage
            }).ToList()
        };
    }

    public async Task<JobSearchResult> RunPlatformAsync(string platformName, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("开始运行平台: {Platform}", platformName);

        var startTime = DateTime.Now;
        int retryAttempt = 0;

        while (retryAttempt <= _retryPolicy.MaxRetries)
        {
            try
            {
                var platformService = GetPlatformService(platformName);
                if (platformService == null)
                {
                    var errorMessage = $"未找到平台服务: {platformName}";
                    _logger.LogError(errorMessage);
                    return new JobSearchResult
                    {
                        Platform = platformName,
                        Success = false,
                        ErrorMessage = errorMessage,
                        StartTime = startTime,
                        EndTime = DateTime.Now
                    };
                }

                // 将服务添加到活跃平台列表
                lock (_activePlatformsLock)
                    _activePlatforms[platformName] = platformService;

                // 创建带超时的取消令牌
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(_retryPolicy.PlatformTimeout);

                var result = await platformService.RunAsync(timeoutCts.Token);

                _logger.LogInformation("平台 {Platform} 运行完成，投递 {Count} 个职位",
                    platformName, result.TotalCount);

                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // 用户取消，不重试
                _logger.LogInformation("平台 {Platform} 运行被用户取消", platformName);
                return new JobSearchResult
                {
                    Platform = platformName,
                    Success = false,
                    ErrorMessage = "操作被用户取消",
                    StartTime = startTime,
                    EndTime = DateTime.Now
                };
            }
            catch (Exception ex)
            {
                retryAttempt++;

                if (_retryPolicy.ShouldRetry(ex, retryAttempt))
                {
                    var delay = _retryPolicy.CalculateDelay(retryAttempt - 1);
                    _logger.LogWarning(ex, "平台 {Platform} 运行失败，第 {Attempt} 次重试，{Delay}ms 后重试",
                        platformName, retryAttempt, delay.TotalMilliseconds);

                    try
                    {
                        await Task.Delay(delay, cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        // 延迟期间被取消
                        return new JobSearchResult
                        {
                            Platform = platformName,
                            Success = false,
                            ErrorMessage = "重试期间操作被取消",
                            StartTime = startTime,
                            EndTime = DateTime.Now
                        };
                    }
                }
                else
                {
                    _logger.LogError(ex, "平台 {Platform} 运行失败，已达到最大重试次数", platformName);
                    return new JobSearchResult
                    {
                        Platform = platformName,
                        Success = false,
                        ErrorMessage = $"运行失败（重试 {retryAttempt - 1} 次）: {ex.Message}",
                        StartTime = startTime,
                        EndTime = DateTime.Now
                    };
                }
            }
            finally
            {
                // 从活跃平台列表中移除
                lock (_activePlatformsLock)
                    _activePlatforms.Remove(platformName);
            }
        }

        // 理论上不会到达这里
        return new JobSearchResult
        {
            Platform = platformName,
            Success = false,
            ErrorMessage = "未知错误",
            StartTime = startTime,
            EndTime = DateTime.Now
        };
    }

    public void StopAll()
    {
        _logger.LogInformation("停止所有活跃平台...");

        List<KeyValuePair<string, IJobPlatformService>> activePlatforms;
        lock (_activePlatformsLock)
        {
            activePlatforms = _activePlatforms.ToList();
            _activePlatforms.Clear();
        }

        foreach (var kvp in activePlatforms)
        {
            try
            {
                _logger.LogInformation("停止平台: {Platform}", kvp.Key);
                kvp.Value.Stop();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "停止平台 {Platform} 时发生错误", kvp.Key);
            }
        }

        _logger.LogInformation("所有平台已停止");
    }

    public List<string> GetAvailablePlatforms()
    {
        return _platformFactories.Keys.Where(key => !key.EndsWith("-original")).ToList();
    }

    /// <summary>
    /// 获取所有平台（包括原始版本）
    /// </summary>
    public List<string> GetAllPlatforms()
    {
        return _platformFactories.Keys.ToList();
    }

    /// <summary>
    /// 获取启用的平台列表（基于配置或默认启用重构版本）
    /// </summary>
    public List<string> GetEnabledPlatforms()
    {
        // 默认启用所有重构后的平台
        return new List<string> { "boss", "zhilian", "job51" };
    }

    public IJobPlatformService? GetPlatformService(string platformName)
    {
        if (_platformFactories.TryGetValue(platformName.ToLower(), out var factory))
        {
            try
            {
                return factory();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "创建平台服务 {Platform} 失败", platformName);
                return null;
            }
        }

        _logger.LogWarning("未找到平台: {Platform}", platformName);
        return null;
    }

    private Dictionary<string, Func<IJobPlatformService>> InitializePlatformFactories()
    {
        return new Dictionary<string, Func<IJobPlatformService>>(StringComparer.OrdinalIgnoreCase)
        {
            // 重构后的服务
            ["boss"] = () => _serviceProvider.GetService(typeof(BossService)) as IJobPlatformService
                ?? throw new InvalidOperationException("BossService not registered"),

            ["zhilian"] = () => _serviceProvider.GetService(typeof(ZhilianService)) as IJobPlatformService
                ?? throw new InvalidOperationException("ZhilianService not registered"),

            ["job51"] = () => _serviceProvider.GetService(typeof(Job51Service)) as IJobPlatformService
                ?? throw new InvalidOperationException("Job51Service not registered"),

            // 旧服务类已移除，仅保留重构版本
        };
    }
}
