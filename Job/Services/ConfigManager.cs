using JobsManage.Models;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;

namespace JobsManage.Services;

/// <summary>
/// 配置管理器
/// 负责配置的加载、验证、保存和热重载
/// </summary>
public class ConfigManager : IDisposable
{
    private readonly ILogger<ConfigManager> _logger;
    private readonly ConfigValidator _validator;
    private readonly string _configFilePath;
    private FileSystemWatcher? _watcher;
    private AppConfig? _currentConfig;
    private DateTime _lastModified;

    public event EventHandler<ConfigChangedEventArgs>? ConfigChanged;

    public ConfigManager(ILogger<ConfigManager> logger, string configFilePath = "appsettings.json")
    {
        _logger = logger;
        _validator = new ConfigValidator();

        
        _configFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, configFilePath);
        _lastModified = DateTime.MinValue;
    }

    /// <summary>
    /// 加载配置文件
    /// </summary>
    public async Task<AppConfig> LoadConfigAsync()
    {
        try
        {

            
            if (!File.Exists(_configFilePath))
            {
                _logger.LogWarning("配置文件不存在: {ConfigPath}，将创建默认配置", _configFilePath);
                var defaultConfig = CreateDefaultConfig();
                await SaveConfigAsync(defaultConfig);
                return defaultConfig;
            }

            // 配置迁移功能已移除，直接加载配置文件

            var json = await File.ReadAllTextAsync(_configFilePath);
            var config = JsonSerializer.Deserialize<AppConfig>(json, GetJsonOptions());

            if (config == null)
            {
                _logger.LogError("配置文件解析失败，使用默认配置");
                return CreateDefaultConfig();
            }

            // 验证配置
            var validationResult = _validator.ValidateConfig(config);
            if (!validationResult.IsValid)
            {
                _logger.LogWarning("配置验证失败:\n{ValidationSummary}", validationResult.GetSummary());
            }
            else
            {
                _logger.LogInformation("配置加载成功");
            }

            _currentConfig = config;
            _lastModified = File.GetLastWriteTime(_configFilePath);

            return config;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载配置文件失败: {ConfigPath}", _configFilePath);
            return CreateDefaultConfig();
        }
    }

    /// <summary>
    /// 保存配置文件
    /// </summary>
    public async Task SaveConfigAsync(AppConfig config)
    {
        try
        {
            // 验证配置
            var validationResult = _validator.ValidateConfig(config);
            if (!validationResult.IsValid)
            {
                throw new InvalidOperationException($"配置验证失败: {string.Join(", ", validationResult.Errors)}");
            }

            var json = JsonSerializer.Serialize(config, GetJsonOptions());
            await File.WriteAllTextAsync(_configFilePath, json);

            _currentConfig = config;
            _lastModified = File.GetLastWriteTime(_configFilePath);

            _logger.LogInformation("配置保存成功: {ConfigPath}", _configFilePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存配置文件失败: {ConfigPath}", _configFilePath);
            throw;
        }
    }

    /// <summary>
    /// 验证配置
    /// </summary>
    public ValidationResult ValidateConfig(AppConfig config)
    {
        return _validator.ValidateConfig(config);
    }

    public ValidationResult ValidatePlatformConfig(AppConfig config, string platformName)
    {
        return _validator.ValidatePlatformConfig(config, platformName);
    }

    /// <summary>
    /// 获取当前配置
    /// </summary>
    public AppConfig? GetCurrentConfig()
    {
        return _currentConfig;
    }

    /// <summary>
    /// 开始监控配置文件变化
    /// </summary>
    public void StartWatching()
    {
        if (_watcher != null)
        {
            return; // 已经在监控
        }

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_configFilePath)) ?? ".";
            var fileName = Path.GetFileName(_configFilePath);

            _watcher = new FileSystemWatcher(directory, fileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true
            };

            _watcher.Changed += OnConfigFileChanged;
            _logger.LogInformation("开始监控配置文件变化: {ConfigPath}", _configFilePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "启动配置文件监控失败");
        }
    }

    /// <summary>
    /// 停止监控配置文件变化
    /// </summary>
    public void StopWatching()
    {
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnConfigFileChanged;
            _watcher.Dispose();
            _watcher = null;
            _logger.LogInformation("停止监控配置文件变化");
        }
    }

    /// <summary>
    /// 创建配置备份
    /// </summary>
    public async Task<string> CreateBackupAsync()
    {
        try
        {
            var backupPath = $"{_configFilePath}.backup.{DateTime.Now:yyyyMMdd_HHmmss}";
            if (File.Exists(_configFilePath))
            {
                await File.WriteAllTextAsync(backupPath, await File.ReadAllTextAsync(_configFilePath));
                _logger.LogInformation("配置备份创建成功: {BackupPath}", backupPath);
                return backupPath;
            }
            else
            {
                throw new FileNotFoundException("配置文件不存在，无法创建备份");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建配置备份失败");
            throw;
        }
    }

    /// <summary>
    /// 从备份恢复配置
    /// </summary>
    public async Task RestoreFromBackupAsync(string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath))
            {
                throw new FileNotFoundException($"备份文件不存在: {backupPath}");
            }

            var backupContent = await File.ReadAllTextAsync(backupPath);
            var config = JsonSerializer.Deserialize<AppConfig>(backupContent, GetJsonOptions());

            if (config == null)
            {
                throw new InvalidOperationException("备份文件格式无效");
            }

            await SaveConfigAsync(config);
            _logger.LogInformation("从备份恢复配置成功: {BackupPath}", backupPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "从备份恢复配置失败: {BackupPath}", backupPath);
            throw;
        }
    }

    /// <summary>
    /// 获取启用的平台列表
    /// </summary>
    public List<string> GetEnabledPlatforms()
    {
        if (_currentConfig == null)
        {
            return new List<string>();
        }

        return _validator.GetEnabledPlatforms(_currentConfig);
    }

    private async void OnConfigFileChanged(object sender, FileSystemEventArgs e)
    {
        try
        {
            // 防止重复触发
            var lastWrite = File.GetLastWriteTime(_configFilePath);
            if (lastWrite <= _lastModified)
            {
                return;
            }

            // 等待文件写入完成
            await Task.Delay(500);

            _logger.LogInformation("检测到配置文件变化，重新加载配置");
            var newConfig = await LoadConfigAsync();

            ConfigChanged?.Invoke(this, new ConfigChangedEventArgs(newConfig, _currentConfig));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "处理配置文件变化时发生异常");
        }
    }

    private AppConfig CreateDefaultConfig()
    {
        return new AppConfig
        {
            Boss = new BossConfig
            {
                Keywords = new List<string> { ".NET", "C#" },
                CityCode = new List<string> { "广州" },
                Salary = "10-30K",
                SayHi = "您好，我对这个职位很感兴趣，希望能有机会进一步沟通。",
                EnableAI = false,
                WaitTime = 10
            },
            Zhilian = new ZhilianConfig
            {
                Keywords = new List<string> { ".NET", "C#" },
                CityCode = "广州",
                Salary = "10000,30000"
            },
            Job51 = new Job51Config
            {
                Keywords = new List<string> { ".NET", "C#" },
                JobArea = "广州",
                Salary = new List<string> { "不限" }
            },
            AI = new AIConfig
            {
                BaseUrl = "https://api.deepseek.com/v1",
                Model = "deepseek-chat",
                Introduce = "我是一名有经验的.NET开发工程师"
            },
            FilterKeywords = new List<string> { "JAVA", "PHP" }
        };
    }

    private JsonSerializerOptions GetJsonOptions()
    {
        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true
        };
    }

    public void Dispose()
    {
        StopWatching();
    }
}

/// <summary>
/// 配置变化事件参数
/// </summary>
public class ConfigChangedEventArgs : EventArgs
{
    public AppConfig NewConfig { get; }
    public AppConfig? OldConfig { get; }

    public ConfigChangedEventArgs(AppConfig newConfig, AppConfig? oldConfig = null)
    {
        NewConfig = newConfig;
        OldConfig = oldConfig;
    }
}
