using JobsManage.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

namespace JobsManage.Services;

/// <summary>
/// 统一数据管理服务
/// 负责所有平台数据的存储、加载、备份和版本控制
/// </summary>
public class DataManager : IDisposable
{
    private readonly ILogger<DataManager> _logger;
    private readonly JobsManage.Data.SQLiteRepository _repository;

    /// <summary>
    /// 获取数据库仓储实例
    /// </summary>
    public JobsManage.Data.SQLiteRepository GetRepository() => _repository;
    private readonly string _dataDirectory;
    private readonly ConcurrentDictionary<string, long> _platformIdCache;
    private readonly JsonSerializerOptions _jsonOptions;
    private bool _disposed = false;

    public DataManager(
        ILogger<DataManager> logger,
        JobsManage.Data.SQLiteRepository repository,
        string dataDirectory = "Data")
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dataDirectory = dataDirectory;
        _platformIdCache = new ConcurrentDictionary<string, long>();
        _jsonOptions = CreateJsonOptions();
    }

    /// <summary>
    /// 加载平台数据
    /// </summary>
    public async Task<Models.PlatformData> LoadPlatformDataAsync(string platformName)
    {
        try
        {
            // 获取或创建平台 ID
            var platformId = await GetOrCreatePlatformIdAsync(platformName);

            // 从数据库加载数据
            var blackCompanies = await _repository.GetBlacklistCompaniesAsync(platformId);
            var blackRecruiters = await _repository.GetBlacklistRecruitersAsync(platformId);
            var blackJobs = await _repository.GetBlacklistJobsAsync(platformId);
            var appliedJobEntries = await _repository.GetAppliedJobsAsync(platformId);
            var viewedJobEntries = await _repository.GetViewedJobsAsync(platformId);

            var data = new Models.PlatformData
            {
                BlackCompanies = blackCompanies,
                BlackRecruiters = blackRecruiters,
                BlackJobs = blackJobs,
                AppliedJobs = appliedJobEntries,  // 直接使用完整对象
                ViewedJobs = viewedJobEntries,    // 加载已浏览不合适职位
                Version = "2.0",
                LastUpdated = DateTime.Now
            };

            _logger.LogInformation(
                "平台 {Platform} 数据加载成功 - 黑名单公司: {BlackCompanies}, 黑名单职位: {BlackJobs}, 已投递: {AppliedJobs}, 已浏览不合适: {ViewedJobs}",
                platformName, data.BlackCompanies.Count, data.BlackJobs.Count, data.AppliedJobs.Count, data.ViewedJobs.Count);

            return data;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载平台 {Platform} 数据失败", platformName);
            return CreateDefaultPlatformData();
        }
    }

    /// <summary>
    /// 获取或创建平台 ID（带缓存）
    /// </summary>
    private async Task<long> GetOrCreatePlatformIdAsync(string platformName)
    {
        if (_platformIdCache.TryGetValue(platformName, out var cachedId))
        {
            return cachedId;
        }

        var platformId = await _repository.GetOrCreatePlatformIdAsync(platformName);
        _platformIdCache[platformName] = platformId;
        return platformId;
    }

   

    /// <summary>
    /// 保存单个已投递职位（实时保存）
    /// </summary>
    /// <param name="platformName">平台名称</param>
    /// <param name="entry">已投递职位记录</param>
    public async Task SaveAppliedJobAsync(string platformName, AppliedJobEntry entry)
    {
        try
        {
            var platformId = await GetOrCreatePlatformIdAsync(platformName);
            entry.PlatformId = platformId;
            entry.RecruiterName = platformName;
            await _repository.AddAppliedJobAsync(entry);

            _logger.LogDebug("已投递职位保存成功: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存已投递职位失败: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
            throw;
        }
    }



    /// <summary>
    /// 检查职位是否已投递
    /// </summary>
    /// <param name="platformName"></param>
    /// <param name="companyName"></param>
    /// <param name="jobName"></param>
    /// <returns></returns>
    public async Task<bool> IsJobAppliedByNameAsync(string platformName, string companyName,string jobName)
    {
        try
        {
            var platformId = await GetOrCreatePlatformIdAsync(platformName);
            return await _repository.IsJobAppliedByNameAsync(platformId,companyName,jobName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查职位是否已投递失败: {jobName}", jobName);
           return false;
        }
    }


    /// <summary>
    /// 检查职位是否已浏览
    /// </summary>
    /// <param name="platformName"></param>
    /// <param name="companyName"></param>
    /// <param name="jobName"></param>
    /// <returns></returns>
    public async Task<bool> IsJobViewedByNameAsync(string platformName, string companyName,string jobName)
    {
        try
        {
            var platformId = await GetOrCreatePlatformIdAsync(platformName);
            return await _repository.IsJobViewedByNameAsync(platformId,companyName,jobName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查职位是否已浏览失败: {jobName}", jobName);
           return false;
        }
    }

    /// <summary>
    /// 是否在黑名单
    /// </summary>
    /// <param name="platformName"></param>
    /// <param name="companyName"></param>
    /// <param name="jobName"></param>
    /// <returns></returns>

    public async Task<bool> IsJobInBlacklist(string platformName, string companyName)
    {

        try
        {
            var platformId = await GetOrCreatePlatformIdAsync(platformName);
            return await _repository.IsCompanyInBlacklistAsync(platformId, companyName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "检查职位是否已浏览失败: {companyName}", companyName);
           
            return false;
        }


    }





    /// <summary>
    /// 保存单个已浏览不合适职位（实时保存）
    /// </summary>
    /// <param name="platformName">平台名称</param>
    /// <param name="entry">已浏览职位记录</param>
    public async Task SaveViewedJobAsync(string platformName, ViewedJobEntry entry)
    {
        try
        {
            var platformId = await GetOrCreatePlatformIdAsync(platformName);
            entry.PlatformId = platformId;

            await _repository.AddViewedJobAsync(entry);

            _logger.LogDebug("已浏览不合适职位保存成功: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存已浏览不合适职位失败: {JobName} - {CompanyName}", entry.JobName, entry.CompanyName);
            throw;
        }
    }



    /// <summary>
    /// 获取数据统计信息
    /// </summary>
    public async Task<DataStatistics> GetDataStatisticsAsync(string platformName)
    {
        try
        {
            // 获取或创建平台 ID
            var platformId = await GetOrCreatePlatformIdAsync(platformName);

            // 从数据库获取统计信息
            var stats = await _repository.GetStatisticsAsync(platformId);

            return new DataStatistics
            {
                PlatformName = platformName,
                BlackCompaniesCount = stats.GetValueOrDefault("BlacklistCompanies", 0),
                BlackRecruitersCount = stats.GetValueOrDefault("BlacklistRecruiters", 0),
                BlackJobsCount = stats.GetValueOrDefault("BlacklistJobs", 0),
                AppliedJobsCount = stats.GetValueOrDefault("AppliedJobs", 0),
                ViewedJobsCount = stats.GetValueOrDefault("ViewedJobs", 0),
                DataVersion = "2.0",
                LastUpdated = DateTime.Now,
                FileSizeBytes = 0,
                FileCreated = DateTime.MinValue,
                FileModified = DateTime.MinValue
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取平台 {Platform} 统计信息失败", platformName);
            throw;
        }
    }



    /// <summary>
    /// 导出数据
    /// </summary>
    public async Task<string> ExportDataAsync(string platformName, string exportPath)
    {
        var data = await LoadPlatformDataAsync(platformName);
        var exportData = new
        {
            ExportTime = DateTime.Now,
            Platform = platformName,
            Data = data
        };

        var json = JsonSerializer.Serialize(exportData, _jsonOptions);
        await File.WriteAllTextAsync(exportPath, json);

        _logger.LogInformation("平台 {Platform} 数据导出成功: {ExportPath}", platformName, exportPath);
        return exportPath;
    }

  

    /// <summary>
    /// 获取所有平台的数据统计
    /// </summary>
    public async Task<List<DataStatistics>> GetAllPlatformStatisticsAsync()
    {
        var statistics = new List<DataStatistics>();
        var platforms = new[] { "Boss直聘", "智联招聘", "前程无忧" };

        foreach (var platform in platforms)
        {
            try
            {
                var stats = await GetDataStatisticsAsync(platform);
                statistics.Add(stats);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "获取平台 {Platform} 统计信息失败", platform);
            }
        }

        return statistics;
    }

    // 私有方法
    private Models.PlatformData CreateDefaultPlatformData()
    {
        return new Models.PlatformData
        {
            BlackCompanies = new List<string>(),
            BlackRecruiters = new List<string>(),
            BlackJobs = new List<string>(),
            AppliedJobs = new List<AppliedJobEntry>(),
            ViewedJobs = new List<ViewedJobEntry>(),
            Version = "2.0",
            LastUpdated = DateTime.Now
        };
    }

    private JsonSerializerOptions CreateJsonOptions()
    {
        return new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };
    }



    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _logger.LogDebug("DataManager 已释放");
    }
}

/// <summary>
/// 数据统计信息
/// </summary>
public class DataStatistics
{
    public string PlatformName { get; set; } = string.Empty;
    public int BlackCompaniesCount { get; set; }
    public int BlackRecruitersCount { get; set; }
    public int BlackJobsCount { get; set; }
    public int AppliedJobsCount { get; set; }
    public int ViewedJobsCount { get; set; }
    public string Version { get; set; } = string.Empty;
    public DateTime LastUpdated { get; set; }
    public long FileSizeBytes { get; set; }
    public DateTime FileCreated { get; set; }
    public DateTime FileModified { get; set; }
    public string DataVersion { get; set; } = string.Empty;
    public string FileSizeFormatted => FormatFileSize(FileSizeBytes);

    private string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F1} GB";
    }
}