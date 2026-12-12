using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Text.Json;

namespace JobsManage.Logging;

/// <summary>
/// 日志增强器
/// 提供性能监控、异步日志和日志聚合功能
/// </summary>
public class LoggingEnhancer : IDisposable
{
    private readonly ILogger<LoggingEnhancer> _logger;
    private readonly Dictionary<string, Stopwatch> _operationTimers;
    private readonly Queue<LogEntry> _logQueue;
    private readonly Timer _flushTimer;
    private readonly SemaphoreSlim _queueSemaphore;
    private readonly object _lockObject = new();
    private bool _disposed = false;

    public LoggingEnhancer(ILogger<LoggingEnhancer> logger)
    {
        _logger = logger;
        _operationTimers = new Dictionary<string, Stopwatch>();
        _logQueue = new Queue<LogEntry>();
        _queueSemaphore = new SemaphoreSlim(1, 1);
        
        // 每5秒刷新一次日志队列
        _flushTimer = new Timer(FlushLogs, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// 开始性能监控
    /// </summary>
    public IDisposable StartPerformanceMonitoring(string operationName, string platformName)
    {
        var key = $"{platformName}:{operationName}";
        
        lock (_lockObject)
        {
            if (_operationTimers.ContainsKey(key))
            {
                _operationTimers[key].Restart();
            }
            else
            {
                _operationTimers[key] = Stopwatch.StartNew();
            }
        }

        return new PerformanceMonitor(this, key, operationName, platformName);
    }

    /// <summary>
    /// 结束性能监控
    /// </summary>
    internal void EndPerformanceMonitoring(string key, string operationName, string platformName)
    {
        TimeSpan elapsed;
        
        lock (_lockObject)
        {
            if (_operationTimers.TryGetValue(key, out var stopwatch))
            {
                stopwatch.Stop();
                elapsed = stopwatch.Elapsed;
                _operationTimers.Remove(key);
            }
            else
            {
                return; // 没有找到对应的计时器
            }
        }

        // 记录性能指标
        _logger.LogPerformanceMetric(platformName, operationName, elapsed.TotalMilliseconds, "ms");

        // 如果操作耗时过长，记录慢操作警告
        var threshold = GetSlowOperationThreshold(operationName);
        if (elapsed > threshold)
        {
            _logger.LogSlowOperation(platformName, operationName, elapsed, threshold);
        }
    }

    /// <summary>
    /// 异步记录日志
    /// </summary>
    public async Task LogAsync(LogLevel level, EventId eventId, string message, params object[] args)
    {
        var logEntry = new LogEntry
        {
            Level = level,
            EventId = eventId,
            Message = message,
            Args = args,
            Timestamp = DateTime.Now,
            ThreadId = Thread.CurrentThread.ManagedThreadId
        };

        await _queueSemaphore.WaitAsync();
        try
        {
            _logQueue.Enqueue(logEntry);
        }
        finally
        {
            _queueSemaphore.Release();
        }
    }

    /// <summary>
    /// 记录结构化数据
    /// </summary>
    public void LogStructuredData(string platformName, string dataType, object data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions 
            { 
                WriteIndented = false,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

            _logger.LogInformation("平台 {Platform} 结构化数据 {DataType}: {Data}",
                platformName, dataType, json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "记录结构化数据失败: {Platform} - {DataType}", platformName, dataType);
        }
    }

    /// <summary>
    /// 记录操作上下文
    /// </summary>
    public IDisposable CreateOperationContext(string platformName, string operationName, Dictionary<string, object>? context = null)
    {
        var contextData = new Dictionary<string, object>
        {
            ["Platform"] = platformName,
            ["Operation"] = operationName,
            ["StartTime"] = DateTime.Now,
            ["ThreadId"] = Thread.CurrentThread.ManagedThreadId
        };

        if (context != null)
        {
            foreach (var kvp in context)
            {
                contextData[kvp.Key] = kvp.Value;
            }
        }

        _logger.LogInformation("开始操作上下文: {@Context}", contextData);

        return new OperationContext(this, contextData);
    }

    /// <summary>
    /// 结束操作上下文
    /// </summary>
    internal void EndOperationContext(Dictionary<string, object> contextData, bool success, string? errorMessage = null)
    {
        contextData["EndTime"] = DateTime.Now;
        contextData["Success"] = success;
        contextData["Duration"] = ((DateTime)contextData["EndTime"] - (DateTime)contextData["StartTime"]).TotalMilliseconds;

        if (!success && !string.IsNullOrEmpty(errorMessage))
        {
            contextData["ErrorMessage"] = errorMessage;
        }

        var logLevel = success ? LogLevel.Information : LogLevel.Warning;
        _logger.Log(logLevel, "结束操作上下文: {@Context}", contextData);
    }

    /// <summary>
    /// 获取性能统计
    /// </summary>
    public Dictionary<string, object> GetPerformanceStatistics()
    {
        lock (_lockObject)
        {
            return new Dictionary<string, object>
            {
                ["ActiveOperations"] = _operationTimers.Count,
                ["QueuedLogs"] = _logQueue.Count,
                ["CurrentTime"] = DateTime.Now
            };
        }
    }

    /// <summary>
    /// 刷新日志队列
    /// </summary>
    private async void FlushLogs(object? state)
    {
        if (_disposed) return;

        await _queueSemaphore.WaitAsync();
        try
        {
            var logsToFlush = new List<LogEntry>();
            
            // 取出所有待刷新的日志
            while (_logQueue.Count > 0)
            {
                logsToFlush.Add(_logQueue.Dequeue());
            }

            // 批量写入日志
            foreach (var logEntry in logsToFlush)
            {
                try
                {
                    _logger.Log(logEntry.Level, logEntry.EventId, logEntry.Message, logEntry.Args);
                }
                catch (Exception ex)
                {
                    // 避免日志记录本身出错导致的循环
                    Console.WriteLine($"日志写入失败: {ex.Message}");
                }
            }
        }
        finally
        {
            _queueSemaphore.Release();
        }
    }

    /// <summary>
    /// 获取慢操作阈值
    /// </summary>
    private TimeSpan GetSlowOperationThreshold(string operationName)
    {
        return operationName.ToLower() switch
        {
            "login" => TimeSpan.FromSeconds(30),
            "search" => TimeSpan.FromSeconds(10),
            "apply" => TimeSpan.FromSeconds(5),
            "pageload" => TimeSpan.FromSeconds(15),
            "dataload" => TimeSpan.FromSeconds(2),
            "datasave" => TimeSpan.FromSeconds(2),
            _ => TimeSpan.FromSeconds(10)
        };
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        
        // 刷新剩余的日志
        FlushLogs(null);
        
        _flushTimer?.Dispose();
        _queueSemaphore?.Dispose();
        
        lock (_lockObject)
        {
            _operationTimers.Clear();
        }
    }
}

/// <summary>
/// 日志条目
/// </summary>
internal class LogEntry
{
    public LogLevel Level { get; set; }
    public EventId EventId { get; set; }
    public string Message { get; set; } = string.Empty;
    public object[] Args { get; set; } = Array.Empty<object>();
    public DateTime Timestamp { get; set; }
    public int ThreadId { get; set; }
}

/// <summary>
/// 性能监控器
/// </summary>
internal class PerformanceMonitor : IDisposable
{
    private readonly LoggingEnhancer _enhancer;
    private readonly string _key;
    private readonly string _operationName;
    private readonly string _platformName;
    private bool _disposed = false;

    public PerformanceMonitor(LoggingEnhancer enhancer, string key, string operationName, string platformName)
    {
        _enhancer = enhancer;
        _key = key;
        _operationName = operationName;
        _platformName = platformName;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _enhancer.EndPerformanceMonitoring(_key, _operationName, _platformName);
    }
}

/// <summary>
/// 操作上下文
/// </summary>
internal class OperationContext : IDisposable
{
    private readonly LoggingEnhancer _enhancer;
    private readonly Dictionary<string, object> _contextData;
    private bool _disposed = false;
    private bool _success = true;
    private string? _errorMessage;

    public OperationContext(LoggingEnhancer enhancer, Dictionary<string, object> contextData)
    {
        _enhancer = enhancer;
        _contextData = contextData;
    }

    public void SetError(string errorMessage)
    {
        _success = false;
        _errorMessage = errorMessage;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _enhancer.EndOperationContext(_contextData, _success, _errorMessage);
    }
}