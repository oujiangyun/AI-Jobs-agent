using JobsManage.AI;
using JobsManage.Models;
using JobsManage.Platforms;
using JobsManage.Services;
using JobsManage.Utils;
using JobsManage.Control;
using JobsManage.Enums;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MonkeyJob.ViewModels;
using MonkeyJob.Control;

namespace MonkeyJob
{
    /// <summary>
    /// 自定义日志记录器，将日志输出到UI界面
    /// </summary>
    public class UILogger<T> : ILogger<T>
    {
        private readonly Action<string> _logAction;

        public UILogger(Action<string> logAction)
        {
            _logAction = logAction;
        }

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            var message = formatter(state, exception);
            var logMessage = $"{DateTime.Now:HH:mm:ss} - [{logLevel}] {message}";

            if (exception != null)
            {
                logMessage += $"\n异常: {exception.Message}";
            }

            _logAction(logMessage);
        }
    }

    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private AppConfig? _appConfig;
        private IJobPlatformManager? _platformManager;
        private ConfigManager? _configManager;
        private DataManager? _dataManager;
        private readonly HttpClient _httpClient;
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<MainWindow> _logger;
        private CancellationTokenSource? _cancellationTokenSource;
        private DateTime _executionStartTime;
        private System.Windows.Threading.DispatcherTimer? _statusTimer;
        private bool _autoScrollEnabled = true;

        private readonly MainViewModel _viewModel;
        private readonly ApplicationWorkflowStore _applicationWorkflowStore = new();
        private readonly Dictionary<string, ApplicationReviewWindow> _applicationReviewWindows = new(StringComparer.Ordinal);

        // UI控件引用（通过FindName动态获取）
        private System.Windows.Controls.TextBlock? _lblBossStats;
        private System.Windows.Controls.TextBlock? _lblZhilianStats;
        private System.Windows.Controls.TextBlock? _lblJob51Stats;
        private System.Windows.Controls.TextBox? _txtDataDetails;

        // AI聊天助手
        private AIChatHelper? _aiChatHelper;
        private CSharpAIService? _resumeProfileAIService;
        private string _resumeProfileSourceName = string.Empty;
        private DateTime? _resumeProfileSavedAt;
        private readonly string _controlSessionId = $"session_{Guid.NewGuid():N}";
        // 授权仅保存在当前 WPF 进程。UI 撤销与 CLI 消耗额度共用同一把锁。
        private readonly object _autonomousApplyLock = new();
        private AutonomousApplyGrant? _autonomousApplyGrant;
        private sealed record AutonomousApplyGrant(string Id, DateTimeOffset ExpiresAt, int Remaining);
        private const int AutonomousApplyMinutes = 30;
        private LocalControlServer? _controlServer;

        public MainWindow(JobsManage.Services.DataManager dataManager)
        {
            InitializeComponent();

            _viewModel = new MainViewModel();
            DataContext = _viewModel;

            // 初始化UI控件引用
            InitializeUIControls();

            // 创建基础服务
            _httpClient = new HttpClient();
            _loggerFactory = LoggerFactory.Create(builder =>
            {
                builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Information);
            });
            _logger = _loggerFactory.CreateLogger<MainWindow>();

            // 使用注入的 DataManager
            _dataManager = dataManager;

        

            // 初始化其他服务（不包括 DataManager）
            InitializeServices();

            _controlServer = new LocalControlServer(HandleControlRequestAsync, message =>
                Dispatcher.BeginInvoke(() => AppendLog(message)));
            _controlServer.Start();
            AppendLog($"本地 AI 控制服务已启动（sessionId: {_controlSessionId}）");
            Closed += async (_, _) =>
            {
                if (_controlServer != null)
                    await _controlServer.DisposeAsync();
            };


           // var aiSeverce2 = new AIService2();
          

            // 加载配置和更新UI
            _ = Task.Run(async () =>
            {
                await LoadConfigAsync();
                Dispatcher.Invoke(() =>
                {
                    UpdateUIFromConfig();
                    CheckLoginStatusOnStartup();
                    AppendLog("智能投递系统启动完成");
                });
            });

            // 在UI完全加载后再初始化聊天助手
            this.Loaded += async (s, e) =>
            {
                try
                {
                    // 等待配置加载完成
                    while (_appConfig == null)
                    {
                        await Task.Delay(100);
                    }
                    
                    // 获取当前选择的角色
                    var roleCombo = FindName("cmbChatRole") as System.Windows.Controls.ComboBox;
                    string selectedRole = "求职助手"; // 默认值
                    if (roleCombo?.SelectedItem != null)
                    {
                        if (roleCombo.SelectedItem is System.Windows.Controls.ComboBoxItem comboBoxItem)
                        {
                            selectedRole = comboBoxItem.Content?.ToString() ?? "求职助手";
                        }
                        else
                        {
                            selectedRole = roleCombo.SelectedItem.ToString() ?? "求职助手";
                        }
                    }
                    
                    // 初始化AI聊天助手
                    var repository = _dataManager?.GetRepository();
                    if (repository == null)
                    {
                        throw new InvalidOperationException("无法获取数据库仓储服务");
                    }
                    _aiChatHelper = new AIChatHelper(this, _appConfig, repository, selectedRole);
                    InitializeChatInterface();
                    _resumeProfileAIService = new CSharpAIService("简历画像", _appConfig.AI);
                    var savedProfile = await _resumeProfileAIService.GetCurrentResumeProfileAsync();
                    if (!string.IsNullOrWhiteSpace(savedProfile))
                    {
                        txtResumeProfile.Text = savedProfile;
                        lblResumeProfileInfo.Text = "已加载数据库中的当前画像；修改后点击保存即可更新。";
                    }
                    AppendLog("AI聊天助手初始化完成");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "AI聊天助手初始化失败");
                    AppendLog($"AI聊天助手初始化失败: {ex.Message}");
                }
            };
        }

        private void InitializeUIControls()
        {
            try
            {
                // 通过名称查找UI控件（只查找可能未自动生成的控件）
                _lblBossStats = FindName("lblBossStats") as System.Windows.Controls.TextBlock;
                _lblZhilianStats = FindName("lblZhilianStats") as System.Windows.Controls.TextBlock;
                _lblJob51Stats = FindName("lblJob51Stats") as System.Windows.Controls.TextBlock;
                _txtDataDetails = FindName("txtDataDetails") as System.Windows.Controls.TextBox;
            }
            catch (Exception ex)
            {
                // 如果初始化失败，记录错误但不阻止程序启动
                System.Diagnostics.Debug.WriteLine($"UI控件初始化失败: {ex.Message}");
            }
        }



        private void InitializeServices()
        {
            try
            {
                // 创建配置管理器
                _configManager = new ConfigManager(_loggerFactory.CreateLogger<ConfigManager>());

                // DataManager 已通过构造函数注入，不需要在这里创建

                AppendLog("服务初始化成功");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "服务初始化失败");
                AppendLog($"服务初始化失败: {ex.Message}");
            }
        }

        private async Task LoadConfigAsync()
        {
            try
            {
                UpdateStatus("状态：加载配置中...");

                if (_configManager == null)
                {
                    throw new InvalidOperationException("配置管理器未初始化");
                }

                _appConfig = await _configManager.LoadConfigAsync();

                // 验证配置
                var validationResult = _configManager.ValidateConfig(_appConfig);
                if (!validationResult.IsValid)
                {
                    AppendLog($"配置验证警告:\n{validationResult.GetSummary()}");

                    // 显示配置问题的友好提示
                    if (validationResult.Errors.Count > 0)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            MessageBox.Show(
                                $"配置文件存在问题:\n{string.Join("\n", validationResult.Errors.Take(3))}\n\n请检查配置设置。",
                                "配置警告",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                        });
                    }
                }

                AppendLog("配置加载成功");
                UpdateStatus("状态：就绪");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载配置失败");
                _appConfig = new AppConfig();
                AppendLog($"配置加载失败: {ex.Message}");
                UpdateStatus("状态：配置加载失败");

                Dispatcher.Invoke(() =>
                {
                    MessageBox.Show(
                        $"配置加载失败: {ex.Message}\n\n将使用默认配置，请检查配置文件。",
                        "配置错误",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                });
            }
        }

        private void UpdateUIFromConfig()
        {
            try
            {
                if (_appConfig == null) return;

                _viewModel.LoadFromConfig(_appConfig);

                AppendLog("UI配置更新完成");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "更新UI配置失败");
                MessageBox.Show($"更新UI配置失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateConfigFromUI()
        {
            try
            {
                if (_appConfig == null) return;

                _viewModel.ApplyToConfig(_appConfig);

                AppendLog("配置从UI更新完成");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "从UI更新配置失败");
                MessageBox.Show($"从UI更新配置失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void btnStart_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UpdateConfigFromUI();

                var selectedPlatforms = GetSelectedPlatforms();
                if (selectedPlatforms.Count == 0)
                {
                    AppendLog("请先选择要运行的平台");
                    UpdateStatus("状态：未选择平台");
                    return;
                }

                if (_configManager != null && _appConfig != null)
                {
                    foreach (var platform in selectedPlatforms)
                    {
                        var validationResult = _configManager.ValidatePlatformConfig(_appConfig, platform);
                        if (!validationResult.IsValid)
                        {
                            var errorMessage = $"{platform} 配置验证失败:\n{string.Join("\n", validationResult.Errors)}";
                            AppendLog(errorMessage);
                            UpdateStatus("状态：配置错误");
                            MessageBox.Show(errorMessage, "配置错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                    }
                }

                await InitializePlatformManagerAsync();

                if (_platformManager == null)
                {
                    AppendLog("平台管理器初始化失败");
                    return;
                }

                var platformManager = _platformManager;
                var platformName = selectedPlatforms[0];
                var cancellationTokenSource = new CancellationTokenSource();
                _cancellationTokenSource = cancellationTokenSource;

                _viewModel.IsStartEnabled = false;
                _viewModel.IsStopEnabled = true;
                _executionStartTime = DateTime.Now;

                AppendLog($"开始运行平台: {string.Join(", ", selectedPlatforms)}");
                UpdateStatus("状态：运行中");

                try
                {
                    // 直接 await，保留 UI 同步上下文，便于在此处及平台实现内部设置断点。
                    var result = await platformManager.RunPlatformAsync(platformName, cancellationTokenSource.Token);

                    if (cancellationTokenSource.IsCancellationRequested ||
                        string.Equals(result.ErrorMessage, "操作被取消", StringComparison.Ordinal))
                    {
                        AppendLog("运行被用户取消");
                        var cancelledSummary = new JobPlatformSummary
                        {
                            StartTime = result.StartTime,
                            EndTime = result.EndTime == default ? DateTime.Now : result.EndTime,
                            PlatformResults = new List<JobSearchResult> { result }
                        };
                        ShowExecutionSummary(cancelledSummary);
                        UpdateStatus("状态：已取消");
                        return;
                    }

                    var summary = new JobPlatformSummary
                    {
                        StartTime = result.StartTime,
                        EndTime = result.EndTime,
                        PlatformResults = new List<JobSearchResult> { result }
                    };

                    ShowExecutionSummary(summary);
                    UpdateStatus(result.StopReason.HasValue ? "状态：岗位匹配已停止" : "状态：完成");
                }
                catch (OperationCanceledException)
                {
                    AppendLog("运行被用户取消");
                    UpdateStatus("状态：已取消");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "运行平台失败: {PlatformName}", platformName);
                    AppendLog($"运行出错:\n{ex}");
                    UpdateStatus("状态：出错");
                }
                finally
                {
                    // 取消只结束当前任务，不应改变平台登录状态；任务结束后按登录状态恢复按钮。
                    _viewModel.IsStartEnabled = _viewModel.IsLoggedIn;
                    _viewModel.IsStopEnabled = false;

                    if (ReferenceEquals(_cancellationTokenSource, cancellationTokenSource))
                    {
                        _cancellationTokenSource = null;
                    }
                    cancellationTokenSource.Dispose();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "启动失败");
                AppendLog($"启动失败:\n{ex}");
                UpdateStatus("状态：启动失败");
                _viewModel.IsStartEnabled = true;
                _viewModel.IsStopEnabled = false;
            }
        }

        private void btnStop_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_cancellationTokenSource == null)
                {
                    AppendLog("当前没有正在运行的任务");
                    return;
                }

                AppendLog("已发送停止请求，等待当前操作响应取消...");
                UpdateStatus("状态：正在取消");
                // 保持开始按钮禁用，等运行任务完成取消收尾后由 finally 恢复。
                _cancellationTokenSource.Cancel();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "停止运行失败");
                AppendLog($"停止运行失败: {ex.Message}");
                UpdateStatus("状态：停止失败");
            }
        }

        private async Task InitializePlatformManagerAsync()
        {
            try
            {
                if (_appConfig == null)
                {
                    throw new InvalidOperationException("配置未加载");
                }

                // 创建AI服务
                var aiLogger = _loggerFactory.CreateLogger<CSharpAIService>();
                var aiService = new CSharpAIService("", _appConfig.AI);

                // 创建平台服务工厂，传递UI日志委托
                var serviceProvider = new SimpleServiceProvider(_httpClient, _loggerFactory, aiService, _appConfig, _dataManager, AppendLog);

                // 创建平台管理器
                var managerLogger = _loggerFactory.CreateLogger<JobPlatformManager>();
                _platformManager = new JobPlatformManager(serviceProvider, managerLogger);

                AppendLog("平台管理器初始化成功");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "平台管理器初始化失败");
                AppendLog($"平台管理器初始化失败: {ex.Message}");
                throw;
            }
        }

        private List<string> GetSelectedPlatforms()
        {
            var platforms = new List<string>();

            if (rbBoss.IsChecked == true)
                platforms.Add("boss");
            if (rbZhilian.IsChecked == true)
                platforms.Add("zhilian");
            if (rbJob51.IsChecked == true)
                platforms.Add("job51");

            return platforms;
        }

        private void ShowExecutionSummary(JobPlatformSummary summary)
        {
            try
            {
                var report = summary.GenerateReport();
                AppendLog("=== 执行汇总报告 ===");
                AppendLog($"总耗时: {summary.TotalDuration.TotalMinutes:F1} 分钟");
                AppendLog($"成功平台: {summary.SuccessfulPlatforms}/{summary.PlatformResults.Count}");
                AppendLog($"总投递: {summary.TotalAppliedJobs} 个职位");

                foreach (var result in summary.PlatformResults)
                {
                    var cancelled = string.Equals(result.ErrorMessage, "操作被取消", StringComparison.Ordinal);
                    var status = result.Success ? "✅" : cancelled ? "⏹️" : "❌";
                    AppendLog($"{status} {result.Platform}: {result.TotalCount} 个职位");
                    if (!result.Success && !string.IsNullOrEmpty(result.ErrorMessage))
                    {
                        AppendLog(cancelled ? "   状态: 用户停止运行" : $"   错误: {result.ErrorMessage}");
                    }

                    foreach (var job in result.AppliedJobs)
                    {
                        AppendLog($"   已投递: {job.CompanyName} | {job.JobName} | {job.Salary} | {job.JobArea}");
                    }
                }

                AppendLog("=== 报告结束 ===");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "显示执行汇总失败");
                AppendLog($"显示执行汇总失败: {ex.Message}");
            }
        }

        private void OpenDefaultBrowser(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                AppendLog($"打开浏览器失败: {ex.Message}");
            }
        }

        private async void btnSaveConfig_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UpdateConfigFromUI();

                if (_configManager != null && _appConfig != null)
                {
                    await _configManager.SaveConfigAsync(_appConfig);
                    AppendLog("配置保存成功");
                }
                else
                {
                    AppendLog("配置管理器未初始化");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存配置失败");
                AppendLog($"保存配置失败: {ex.Message}");
            }
        }

        private void btnClearLog_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.ClearLog();
            AppendLog("日志已清空");
        }

        private void AppendLog(string message)
        {
            if (_viewModel == null) return;
            Dispatcher.Invoke(() =>
            {
                _viewModel.AppendLog(message);

                if (_autoScrollEnabled && txtLog != null)
                {
                    txtLog.ScrollToEnd();
                }
            });
        }

        private void UpdateStatus(string status)
        {
            if (_viewModel == null) return;
            Dispatcher.Invoke(() =>
            {
                _viewModel.SetStatus(status);
            });
        }

        private void btnAutonomousApply_Click(object sender, RoutedEventArgs e)
        {
            lock (_autonomousApplyLock)
            {
                if (GetActiveAutonomousApplyGrant() != null)
                {
                    _autonomousApplyGrant = null;
                    RefreshAutonomousApplyButton();
                    AppendLog("已撤销 AI 自主投递授权。");
                    return;
                }
            }

            var dialog = new AutonomousApplyGrantWindow(AutonomousApplyMinutes) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            // 采用本次确认的额度，提交时仍按实际发起次数扣减。
            var submissionLimit = dialog.SubmissionLimit;
            lock (_autonomousApplyLock)
            {
                _autonomousApplyGrant = new(Guid.NewGuid().ToString("N"),
                    DateTimeOffset.UtcNow.AddMinutes(AutonomousApplyMinutes), submissionLimit);
            }
            RefreshAutonomousApplyButton();
            AppendLog($"已授权本地 CLI 自主投递智联岗位，{AutonomousApplyMinutes} 分钟内最多 {submissionLimit} 次。");
        }

        // 调用方持锁读取。过期和用尽额度的授权均不可用于发起点击。
        private AutonomousApplyGrant? GetActiveAutonomousApplyGrant() =>
            _autonomousApplyGrant is { Remaining: > 0 } grant && grant.ExpiresAt > DateTimeOffset.UtcNow ? grant : null;

        private void RefreshAutonomousApplyButton()
        {
            lock (_autonomousApplyLock)
            {
                var grant = GetActiveAutonomousApplyGrant();
                btnAutonomousApply.Content = grant == null ? "授权 AI 自主投递" : $"撤销 AI 自主投递（剩余 {grant.Remaining} 次）";
            }
        }

        private void RevokeAutonomousApplyOnUncertain(StoredApplication application)
        {
            if (application.AutonomousGrantId == null) return;

            lock (_autonomousApplyLock)
            {
                if (_autonomousApplyGrant?.Id != application.AutonomousGrantId) return;
                _autonomousApplyGrant = null;
            }
            Dispatcher.BeginInvoke(RefreshAutonomousApplyButton);
            AppendLog("因本次投递结果待核实，已撤销当前 AI 自主投递授权。");
        }

        private async Task<object> HandleControlRequestAsync(JsonElement request, CancellationToken cancellationToken)
        {
            string? ReadString(JsonElement source, string name) =>
                source.ValueKind == JsonValueKind.Object && source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;

            var requestId = ReadString(request, "requestId");
            var operation = ReadString(request, "operation");
            var requestedVersion = ReadString(request, "schemaVersion");
            var requestedSession = ReadString(request, "sessionId");
            var arguments = request.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object
                ? args
                : default;

            object Reply(string status, object? data, object? error, params string[] allowedActions) => new
            {
                schemaVersion = PipeProtocol.SchemaVersion,
                requestId,
                operationId = (string?)null,
                status,
                data,
                error,
                allowedActions,
                timestamp = DateTimeOffset.Now
            };

            object Fail(string code, string message, bool retryable = false) => Reply("FAILED", null,
                new { code, message, retryable, recoveryActions = Array.Empty<string>() });

            if (request.ValueKind != JsonValueKind.Object || requestedVersion != PipeProtocol.SchemaVersion || string.IsNullOrWhiteSpace(requestId))
                return Fail("INVALID_REQUEST", "请求必须包含支持的 schemaVersion 和 requestId。");
            if (!string.IsNullOrWhiteSpace(requestedSession) && requestedSession != _controlSessionId)
                return Fail("SESSION_NOT_FOUND", "sessionId 不属于当前 WPF 实例；请先运行 app.status。");
            if (string.IsNullOrWhiteSpace(operation))
                return Fail("INVALID_REQUEST", "缺少 operation。");
            if (! _applicationWorkflowStore.IsHealthy && (operation.StartsWith("jobs.", StringComparison.Ordinal) || operation.StartsWith("application.", StringComparison.Ordinal)))
                return Reply("NEEDS_HUMAN", null,
                    new { code = "WORKFLOW_STORE_UNAVAILABLE", message = "本地岗位/申请状态文件无法读取，已停止搜索和投递写入以避免覆盖历史记录。请备份并人工检查 %LOCALAPPDATA%\\AIJobsAgent\\cli-workflow.json。", retryable = false, recoveryActions = new[] { "application.status" } },
                    "application.status");

            var controlStage = "request";
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (operation)
                {
                    case "app.status":
                        AutonomousApplyGrant? activeGrant;
                        lock (_autonomousApplyLock)
                            activeGrant = GetActiveAutonomousApplyGrant();
                        return Reply("SUCCESS", new
                        {
                            sessionId = _controlSessionId,
                            appVersion = GetType().Assembly.GetName().Version?.ToString(),
                            processId = Environment.ProcessId,
                            browserReady = PlaywrightUtil.IsReady,
                            browser = await GetBrowserWindowStatus(),
                            busy = false,
                            autonomousApply = new { active = activeGrant != null, sourceId = "zhilian", remaining = activeGrant?.Remaining ?? 0, expiresAt = activeGrant?.ExpiresAt },
                            sources = new[] { "boss", "zhilian", "job51" }
                        }, null, "browser.status", "browser.window.status", "auth.status", "auth.login.start", "jobs.search", "jobs.detail", "application.decide", "application.prepare", "application.status");

                    case "browser.status":
                    {
                        return Reply("SUCCESS", await GetBrowserWindowStatus(), null,
                            "browser.window.status", "browser.open", "browser.snapshot", "browser.close", "auth.status", "jobs.search", "jobs.detail", "application.decide", "application.status");
                    }

                    case "browser.window.status":
                    {
                        return Reply("SUCCESS", await GetBrowserWindowStatus(), null,
                            "browser.status", "browser.snapshot", "browser.open", "auth.status");
                    }

                    case "browser.snapshot":
                    {
                        var page = TryGetCurrentBrowserPage();
                        if (page == null) return Reply("NEEDS_HUMAN", null,
                            new { code = "BROWSER_NOT_READY", message = "浏览器尚未打开，请先调用 auth.login.start 或 browser.open。", retryable = true, recoveryActions = new[] { "auth.login.start" } },
                            "browser.open", "auth.login.start");
                        return Reply("SUCCESS", new { sessionId = _controlSessionId, pageVersion = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(), page = await SnapshotControlPageAsync(page) }, null,
                            "browser.open", "auth.status", "jobs.search", "jobs.detail", "application.decide");
                    }

                    case "browser.open":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant();
                        var url = ReadString(arguments, "url");
                        if (!TryResolvePlatform(sourceId, out var platform))
                            return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        if (url != null && (!Uri.TryCreate(url, UriKind.Absolute, out var requestedUri) ||
                            requestedUri.Scheme != Uri.UriSchemeHttps || !IsPlatformHost(platform.Host, requestedUri.Host)))
                            return Fail("INVALID_URL", "url 必须是该招聘来源的 HTTPS 页面。");

                        await PlaywrightUtil.InitAsync();
                        var page = PlaywrightUtil.GetPageObject();
                        await page.GotoAsync(url ?? platform.HomeUrl, new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
                        return Reply("SUCCESS", new { sessionId = _controlSessionId, page = await SnapshotControlPageAsync(page) }, null,
                            "browser.snapshot", "auth.status", "jobs.search", "jobs.detail", "application.decide");
                    }

                    case "jobs.search":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant() ?? "zhilian";
                        if (sourceId != "zhilian")
                            return Fail("UNSUPPORTED_SOURCE", "WPF jobs.search 当前仅支持 zhilian。其他平台尚未接入搜索适配器。");

                        var keyword = ReadString(arguments, "keyword")?.Trim();
                        if (string.IsNullOrWhiteSpace(keyword))
                            return Fail("INVALID_ARGUMENT", "jobs.search 必须提供非空 keyword。");

                        var city = ReadString(arguments, "city")?.Trim();
                        if (string.IsNullOrWhiteSpace(city)) city = "广州";
                        var normalizedCity = city.EndsWith("市", StringComparison.Ordinal) ? city[..^1] : city;
                        var cityCode = ZhilianEnumsExtensions.GetCityCodeByName(normalizedCity);
                        if (cityCode == "0" && !string.Equals(normalizedCity, "不限", StringComparison.Ordinal))
                            return Fail("UNSUPPORTED_CITY", "当前智联搜索支持广州、北京、上海、深圳、武汉、成都和不限。请使用这些城市之一。");

                        var maxResults = 15;
                        if (arguments.TryGetProperty("maxResults", out var maxElement) && maxElement.ValueKind == JsonValueKind.Number && maxElement.TryGetInt32(out var requestedMax))
                            maxResults = Math.Clamp(requestedMax, 1, 30);

                        await PlaywrightUtil.InitAsync();
                        var page = PlaywrightUtil.GetPageObject();
                        // The legacy sou.zhaopin.com endpoint now redirects to the generic
                        // homepage. Use the current first-party search form so Zhaopin can
                        // generate its opaque /sou/... search route.
                        page.SetDefaultTimeout(8000);
                        page.SetDefaultNavigationTimeout(15000);
                        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var currentSearchUri) ||
                            !IsPlatformHost("zhaopin.com", currentSearchUri.Host) ||
                            !currentSearchUri.AbsolutePath.Equals("/jobs/", StringComparison.OrdinalIgnoreCase))
                        {
                            controlStage = "search.navigate_home";
                            await page.GotoAsync("https://www.zhaopin.com/jobs/", new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
                            await page.WaitForLoadStateAsync(Microsoft.Playwright.LoadState.DOMContentLoaded);
                        }

                        controlStage = "search.find_keyword_input";
                        var keywordInput = page.GetByPlaceholder("搜索职位、公司", new() { Exact = true });
                        if (await keywordInput.CountAsync() != 1)
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                new { code = "SEARCH_FORM_NOT_FOUND", message = "未找到唯一的智联职位搜索框；请检查页面后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                "browser.snapshot");

                        var citySelectionValue = "";
                        // The current /jobs/ SPA uses a location picker. Its city is
                        // not controlled by the legacy /sou/ route alone, so select
                        // and verify it in the page before submitting the keyword.
                        if (cityCode != "0")
                        {
                            var cityInput = page.GetByPlaceholder("搜索城市名/区县", new() { Exact = true });
                            if (await cityInput.CountAsync() != 1)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                    new { code = "CITY_FILTER_NOT_FOUND", message = "未找到智联城市筛选框；未执行搜索。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");

                            var province = normalizedCity switch
                            {
                                "广州" or "深圳" => "广东",
                                "武汉" => "湖北",
                                "成都" => "四川",
                                "北京" => "北京",
                                "上海" => "上海",
                                _ => ""
                            };
                            controlStage = "search.open_city_filter";
                            var cityFilterOpened = false;
                            if (await cityInput.IsVisibleAsync())
                            {
                                await cityInput.ClickAsync(new Microsoft.Playwright.LocatorClickOptions { Force = true });
                                cityFilterOpened = true;
                            }
                            else if (await ClickUniqueVisibleTextAsync(page, "地区"))
                            {
                                cityFilterOpened = true;
                            }
                            if (cityFilterOpened)
                            {
                                controlStage = "search.select_city_province";
                                if (!await ClickUniqueVisibleTextAsync(page, province))
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                        new { code = "CITY_PROVINCE_NOT_SELECTABLE", message = "智联城市选择器未显示唯一的目标省市；请手动选择城市后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                        "browser.snapshot");
                                if (province != normalizedCity)
                                {
                                    controlStage = "search.select_city_name";
                                    if (!await ClickUniqueVisibleTextAsync(page, normalizedCity))
                                        return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                            new { code = "CITY_NOT_SELECTABLE", message = "智联城市选择器未显示唯一的目标城市；请手动选择城市后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                            "browser.snapshot");
                                }
                            }
                            else
                            {
                                // The current /jobs/ layout exposes the selected location as
                                // a chip (for example 番禺区) rather than an editable field.
                                // Continue and verify the requested city against each card.
                                await page.Keyboard.PressAsync("Escape");
                            }
                            try { citySelectionValue = (await cityInput.InputValueAsync()).Trim(); } catch { }
                        }

                        // New Zhaopin pages may update the result list in-place and keep
                        // the browser at /jobs/. Capture the existing cards so that a
                        // changed SPA result list can be distinguished from home-page
                        // recommendations without trusting the URL alone.
                        var selectors = SearchSelectors.Load(sourceId);
                        var cardSelector = $"{selectors.GetProperty("resultContainer").GetString()} {selectors.GetProperty("resultItem").GetString()}";
                        var fallbackSelector = selectors.GetProperty("fallbackResultItem").GetString();
                        var baselineJobFingerprint = await GetZhilianJobLinkFingerprintAsync(page, cardSelector, fallbackSelector);
                        controlStage = "search.fill_keyword";
                        await keywordInput.FillAsync(keyword);
                        controlStage = "search.submit_keyword";
                        var searchButton = page.GetByRole(Microsoft.Playwright.AriaRole.Button,
                            new() { Name = "搜索", Exact = true });
                        if (await searchButton.CountAsync() == 1 && await searchButton.First.IsVisibleAsync() && await searchButton.First.IsEnabledAsync())
                            await searchButton.First.ClickAsync();
                        else
                            await keywordInput.PressAsync("Enter", new() { Timeout = 5000 });

                        controlStage = "search.wait_results";
                        var routeConfirmed = false;
                        var cardsChanged = false;
                        var waitUntil = DateTime.UtcNow.AddSeconds(12);
                        while (DateTime.UtcNow < waitUntil)
                        {
                            if (Uri.TryCreate(page.Url, UriKind.Absolute, out var currentResultsUri) &&
                                IsPlatformHost("zhaopin.com", currentResultsUri.Host) &&
                                currentResultsUri.AbsolutePath.StartsWith("/sou/", StringComparison.OrdinalIgnoreCase))
                            {
                                routeConfirmed = true;
                                break;
                            }

                            var currentFingerprint = await GetZhilianJobLinkFingerprintAsync(page, cardSelector, fallbackSelector);
                            cardsChanged = !string.IsNullOrWhiteSpace(currentFingerprint) &&
                                !string.Equals(currentFingerprint, "[]", StringComparison.Ordinal) &&
                                !string.Equals(currentFingerprint, baselineJobFingerprint, StringComparison.Ordinal);
                            if (cardsChanged) break;
                            await page.WaitForTimeoutAsync(250);
                        }

                        controlStage = "search.verify_results";
                        var pageUrl = SafePageUrl(page.Url);
                        var retainedKeyword = false;
                        try
                        {
                            retainedKeyword = string.Equals(
                                (await keywordInput.InputValueAsync()).Trim(), keyword, StringComparison.OrdinalIgnoreCase);
                        }
                        catch { }
                        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var resultsUri) ||
                            !IsPlatformHost("zhaopin.com", resultsUri.Host) || (!routeConfirmed && (!cardsChanged || !retainedKeyword)))
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                new { code = "SEARCH_RESULTS_UNCONFIRMED", message = "智联页面没有确认搜索结果路由或岗位卡片变化；未返回或保存任何岗位。请检查页面后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                "browser.snapshot");

                        if (routeConfirmed)
                        {
                            // Preserve the keyword token generated by Zhaopin. Only
                            // rewrite the documented city segment when it exists.
                            var cityRoutePattern = new System.Text.RegularExpressions.Regex(@"/jl\d+/",
                                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (cityRoutePattern.IsMatch(resultsUri.AbsolutePath))
                            {
                                var cityFilteredPath = cityRoutePattern.Replace(resultsUri.AbsolutePath, $"/jl{cityCode}/", 1);
                                if (!string.Equals(cityFilteredPath, resultsUri.AbsolutePath, StringComparison.OrdinalIgnoreCase))
                                {
                                    var cityFilteredUrl = new UriBuilder(resultsUri) { Path = cityFilteredPath }.Uri.AbsoluteUri;
                                    controlStage = "search.navigate_city_results";
                                    await page.GotoAsync(cityFilteredUrl, new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
                                    await page.WaitForLoadStateAsync(Microsoft.Playwright.LoadState.DOMContentLoaded);
                                    pageUrl = SafePageUrl(page.Url);
                                    if (!Uri.TryCreate(page.Url, UriKind.Absolute, out resultsUri) ||
                                        !resultsUri.AbsolutePath.Contains($"/jl{cityCode}/", StringComparison.OrdinalIgnoreCase))
                                        return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                            new { code = "CITY_ROUTE_NOT_CONFIRMED", message = "智联未确认请求的城市搜索结果；未保存岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                            "browser.snapshot");
                                }
                            }
                            else if (cityCode != "0")
                            {
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                    new { code = "SEARCH_CITY_NOT_CONFIRMED", message = "搜索页路由没有城市标识，无法确认结果符合请求城市；未保存岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");
                            }
                        }

                        controlStage = "search.wait_job_cards";
                        try { await page.Locator($"{cardSelector}, {fallbackSelector}").First.WaitForAsync(new() { Timeout = 8000 }); }
                        catch (TimeoutException) { }

                        controlStage = "search.parse_job_cards";
                        // 将配置作为 JSON 字符串传入，避免 Playwright 对 JsonElement 参数执行不兼容的转换。
                        var jobs = await page.EvaluateAsync<JsonElement>("""
                            ({ maxResults, selectorsJson, cardSelector, fallbackSelector }) => {
                              const selectors = JSON.parse(selectorsJson);
                              const fields = selectors.fields;
                              const cards = Array.from(document.querySelectorAll(cardSelector));
                              const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                              const firstText = (root, selectors) => {
                                for (const selector of selectors) {
                                  const element = root.querySelector(selector);
                                  const value = norm(element?.innerText || element?.textContent);
                                  if (value) return value;
                                }
                                return '';
                              };
                              const safeUrl = root => {
                                const anchor = root.matches?.(fallbackSelector)
                                  ? root : root.querySelector(fields.link.join(","));
                                const raw = anchor?.getAttribute('href') || root.getAttribute('data-url') || root.getAttribute('data-href');
                                if (!raw) return '';
                                try {
                                  const url = new URL(raw, location.href);
                                  return /(^|\.)zhaopin\.com$/i.test(url.hostname) && /(^|\/)(jobdetail|job_detail)\//i.test(url.pathname) ? url.href : '';
                                } catch { return ''; }
                              };
                              if (cards.length) return cards.slice(0, maxResults).map(card => {
                                const lines = (card.innerText || card.textContent || '').split(/\n+/).map(norm).filter(Boolean);
                                return {
                                  title: firstText(card, fields.title) || lines[0] || '',
                                  url: safeUrl(card), text: norm(card.innerText || card.textContent).slice(0, 1200),
                                  company: firstText(card, fields.company),
                                  salary: firstText(card, fields.salary),
                                  location: firstText(card, fields.location)
                                };
                              }).filter(job => job.title && job.title.length <= 160);

                              // Compatibility fallback for older result pages.
                              const anchors = Array.from(document.querySelectorAll(fallbackSelector));
                              const seen = new Set();
                              const jobs = [];
                              for (const a of anchors) {
                                const url = safeUrl(a);
                                if (!url || seen.has(url)) continue;
                                seen.add(url);
                                const anchorTitle = norm(a.innerText || a.textContent);
                                let node = a;
                                let card = a;
                                for (let i = 0; i < 7 && node.parentElement; i++) {
                                  node = node.parentElement;
                                  const text = (node.innerText || '').replace(/\s+/g, ' ').trim();
                                  if (text.length > 1800) break;
                                  if (text.length >= anchorTitle.length + 20) card = node;
                                }
                                const lines = (card.innerText || '').split(/\n+/).map(norm).filter(Boolean);
                                const title = firstText(card, selectors.fallbackFields.title) || lines[0] || '';
                                if (!title || title.startsWith('查看')) continue;
                                const text = norm(card.innerText || title).slice(0, 1200);
                                jobs.push({
                                  title, url, text, company: firstText(card, selectors.fallbackFields.company),
                                  salary: firstText(card, selectors.fallbackFields.salary),
                                  location: firstText(card, selectors.fallbackFields.location)
                                });
                                if (jobs.length >= maxResults) break;
                              }
                              return jobs;
                            }
                            """, new { maxResults, selectorsJson = selectors.GetRawText(), cardSelector, fallbackSelector });

                        // The new layout renders the list as div.job-card and places the
                        // selected job's full description in div.job-description__content.
                        // When a card has no direct link, select it and read the detail
                        // panel's job URL so every stored ID remains tied to that card.
                        var modernCards = page.Locator(cardSelector);
                        var modernCardCount = Math.Min(await modernCards.CountAsync(), maxResults);
                        var unresolvedJobCount = 0;
                        if (modernCardCount > 0)
                        {
                            var expandedJobs = new List<JsonElement>();
                            for (var index = 0; index < modernCardCount; index++)
                            {
                                var card = modernCards.Nth(index);
                                try
                                {
                                    var cardData = await card.EvaluateAsync<JsonElement>("""
                                        (element, fieldsJson) => {
                                          const fields = JSON.parse(fieldsJson);
                                          const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                                          const first = selectors => { for (const selector of selectors) { const e=element.querySelector(selector); const t=norm(e?.innerText||e?.textContent); if(t)return t; } return ''; };
                                          const lines=(element.innerText||element.textContent||'').split(/\n+/).map(norm).filter(Boolean);
                                          const a=element.querySelector(fields.link.join(","));
                                          const raw=a?.getAttribute('href')||element.getAttribute('data-url')||element.getAttribute('data-href')||'';
                                          let url=''; try { const u=new URL(raw,location.href); if(/(^|\.)zhaopin\.com$/i.test(u.hostname)&&/(^|\/)(jobdetail|job_detail)\//i.test(u.pathname))url=u.href; } catch {}
                                          return {title:first(fields.title)||lines[0]||'',
                                            url,text:norm(element.innerText||element.textContent).slice(0,1200),
                                            company:first(fields.company),salary:first(fields.salary),
                                            location:first(fields.location),
                                            selected:/active|selected|current/i.test(String(element.className||''))||element.getAttribute('aria-selected')==='true'};
                                        }
                                        """, selectors.GetProperty("fields").GetRawText());
                                    if (!cardData.TryGetProperty("title", out var titleValue) || string.IsNullOrWhiteSpace(titleValue.GetString())) continue;

                                    var directUrl = cardData.TryGetProperty("url", out var directUrlValue) ? directUrlValue.GetString() : null;
                                    var cardWasSelected = cardData.TryGetProperty("selected", out var selectedValue) && selectedValue.ValueKind == JsonValueKind.True;
                                    var previousDetailUrl = await GetSelectedZhilianJobUrlAsync(page);
                                    await card.ClickAsync(new Microsoft.Playwright.LocatorClickOptions { Timeout = 5000 });
                                    var selectedDetailUrl = "";
                                    var detailAssociationConfirmed = false;
                                    for (var attempt = 0; attempt < 12; attempt++)
                                    {
                                        selectedDetailUrl = await GetSelectedZhilianJobUrlAsync(page);
                                        if (!string.IsNullOrWhiteSpace(selectedDetailUrl) &&
                                            (SameZhilianJobUrl(directUrl, selectedDetailUrl) || !SameZhilianJobUrl(previousDetailUrl, selectedDetailUrl)))
                                        {
                                            detailAssociationConfirmed = true;
                                            break;
                                        }
                                        await page.WaitForTimeoutAsync(250);
                                    }
                                    if (!detailAssociationConfirmed && cardWasSelected && index == 0)
                                        detailAssociationConfirmed = !string.IsNullOrWhiteSpace(selectedDetailUrl);
                                    if (string.IsNullOrWhiteSpace(directUrl) && !detailAssociationConfirmed) continue;
                                    if (string.IsNullOrWhiteSpace(directUrl)) directUrl = selectedDetailUrl;
                                    else if (detailAssociationConfirmed && !string.IsNullOrWhiteSpace(selectedDetailUrl) && !SameZhilianJobUrl(directUrl, selectedDetailUrl))
                                        directUrl = selectedDetailUrl;
                                    if (string.IsNullOrWhiteSpace(directUrl)) continue;
                                    if (string.IsNullOrWhiteSpace(directUrl)) continue;

                                    var detailText = detailAssociationConfirmed ? await page.EvaluateAsync<string>("""
                                        () => (document.querySelector('.job-description__content')?.innerText||'').replace(/\s+/g,' ').trim().slice(0,6000)
                                        """) : "";
                                    var cardTextValue = cardData.TryGetProperty("text", out var cardTextElement) ? cardTextElement.GetString() ?? "" : "";
                                    var locationValue = cardData.TryGetProperty("location", out var locationElement) ? locationElement.GetString() ?? "" : "";
                                    if (string.IsNullOrWhiteSpace(locationValue)) locationValue = cardTextValue;
                                    expandedJobs.Add(JsonSerializer.SerializeToElement(new
                                    {
                                        title = titleValue.GetString(), url = directUrl, text = cardTextValue, description = detailText,
                                        company = cardData.TryGetProperty("company", out var companyElement) ? companyElement.GetString() ?? "" : "",
                                        salary = cardData.TryGetProperty("salary", out var salaryElement) ? salaryElement.GetString() ?? "" : "",
                                        location = locationValue,
                                        combinedText = string.Join(" ", cardTextValue, detailText)
                                    }));
                                }
                                catch (Microsoft.Playwright.PlaywrightException)
                                {
                                    // Ignore a card that becomes stale while the SPA updates.
                                }
                            }
                            unresolvedJobCount = modernCardCount - expandedJobs.Count;
                            if (expandedJobs.Count == 0)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, candidates = jobs, page = await SnapshotControlPageAsync(page) },
                                    new { code = "JOB_DETAIL_LINK_NOT_FOUND", message = "已识别智联新版岗位卡片，但未能从卡片或对应详情面板取得稳定岗位链接；未保存岗位，请检查页面结构。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");
                            jobs = JsonSerializer.SerializeToElement(expandedJobs);
                        }

                        if (!routeConfirmed)
                        {
                            var queryTerms = keyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                            var matchingJobs = new List<JsonElement>();
                            var filterDiagnostics = new List<object>();
                            foreach (var candidate in jobs.EnumerateArray())
                            {
                                var title = candidate.TryGetProperty("title", out var titleElement) ? titleElement.GetString() ?? "" : "";
                                var text = candidate.TryGetProperty("text", out var textElement) ? textElement.GetString() ?? "" : "";
                                var description = candidate.TryGetProperty("description", out var descriptionElement) ? descriptionElement.GetString() ?? "" : "";
                                var combined = candidate.TryGetProperty("combinedText", out var combinedElement) ? combinedElement.GetString() ?? "" : "";
                                var searchable = string.Join(" ", title, text, description, combined);
                                var keywordMatched = queryTerms.Length == 0 || queryTerms.Any(term => searchable.Contains(term, StringComparison.OrdinalIgnoreCase));
                                var location = candidate.TryGetProperty("location", out var locationElement) ? locationElement.GetString() ?? "" : "";
                                var cityMatched = cityCode == "0" || location.Contains(normalizedCity, StringComparison.OrdinalIgnoreCase);
                                filterDiagnostics.Add(new { title, location, keywordMatched, cityMatched });
                                if (keywordMatched && cityMatched) matchingJobs.Add(candidate);
                            }
                            jobs = JsonSerializer.SerializeToElement(matchingJobs);
                            if (jobs.GetArrayLength() == 0)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, citySelectionValue, pageUrl, candidates = filterDiagnostics, page = await SnapshotControlPageAsync(page) },
                                    new { code = "SEARCH_FILTERS_NOT_CONFIRMED", message = "页面虽有岗位卡片，但无法从卡片确认关键词和城市均匹配；未保存岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");
                        }

                        if (jobs.GetArrayLength() == 0)
                        {
                            var pageText = await page.Locator("body").InnerTextAsync();
                            if (pageText.Contains("安全验证") || pageText.Contains("滑动验证") || pageText.Contains("访问受限"))
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                    new { code = "VERIFICATION_REQUIRED", message = "智联要求人工完成页面验证；请处理后重新发起搜索。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                    "browser.snapshot");
                            if (pageText.Contains("暂无") || pageText.Contains("没有找到") || pageText.Contains("无匹配"))
                                return Reply("SUCCESS", new { sourceId, keyword, city, page = 1, resultCount = 0, jobs = Array.Empty<object>(), pageUrl }, null,
                                    "jobs.search", "browser.snapshot", "auth.status");
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                new { code = "SEARCH_RESULTS_UNRECOGNIZED", message = "已进入智联搜索页，但没有识别到有效岗位卡片；没有保存无效结果。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                "browser.snapshot");
                        }

                        var storedJobs = new List<object>();
                        foreach (var item in jobs.EnumerateArray())
                        {
                            var url = item.TryGetProperty("url", out var urlElement) ? urlElement.GetString() : null;
                            var title = item.TryGetProperty("title", out var titleElement) ? titleElement.GetString() : null;
                            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title) ||
                                !Uri.TryCreate(url, UriKind.Absolute, out var jobUri) || !IsPlatformHost("zhaopin.com", jobUri.Host) ||
                                !IsZhilianJobDetailUrl(jobUri)) continue;
                            var saved = _applicationWorkflowStore.UpsertJob("zhilian", url, title,
                                item.TryGetProperty("text", out var textElement) ? textElement.GetString() ?? "" : "");
                            saved.CompanyName = item.TryGetProperty("company", out var companyElement) ? companyElement.GetString() ?? "" : "";
                            saved.Salary = item.TryGetProperty("salary", out var salaryElement) ? salaryElement.GetString() ?? "" : "";
                            saved.Location = item.TryGetProperty("location", out var locationElement) ? locationElement.GetString() ?? "" : "";
                            saved.Description = item.TryGetProperty("description", out var descriptionElement) ? descriptionElement.GetString() ?? "" : "";
                            _applicationWorkflowStore.SaveJob(saved);
                            storedJobs.Add(new { jobId = saved.Id, sourceId = saved.SourceId, title = saved.Title, company = saved.CompanyName, salary = saved.Salary, location = saved.Location, url = saved.Url, text = saved.SearchText, description = saved.Description, decision = saved.Decision });
                        }

                        return Reply("SUCCESS", new
                        {
                            sourceId,
                            keyword,
                            city,
                            page = 1,
                            resultCount = storedJobs.Count,
                            unresolvedJobCount,
                            jobs = storedJobs,
                            pageUrl
                        }, null, "jobs.detail", "application.decide", "application.status", "browser.snapshot", "auth.status");
                    }

                    case "jobs.detail":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        if (string.IsNullOrWhiteSpace(jobId)) return Fail("INVALID_ARGUMENT", "jobs.detail 必须提供 jobId。");
                        var job = _applicationWorkflowStore.GetJob(jobId);
                        if (job == null) return Fail("JOB_NOT_FOUND", "未找到该岗位；请重新搜索并使用返回的 jobId。", false);
                        if (job.SourceId != "zhilian") return Fail("UNSUPPORTED_SOURCE", "当前岗位详情适配器只支持智联招聘。", false);

                        await PlaywrightUtil.InitAsync();
                        var page = PlaywrightUtil.GetPageObject();
                        await page.GotoAsync(job.Url, new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
                        try { await page.Locator(".job-description__content, h3.summary-plane__title, button.a-button.job-detail-summary__apply, button:has-text('立即投递')").First.WaitForAsync(new() { Timeout = 10000 }); }
                        catch (TimeoutException) { }
                        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var detailUri) || !IsZhilianJobDetailUrl(detailUri))
                            return Reply("NEEDS_HUMAN", new { jobId, page = await SnapshotControlPageAsync(page) },
                                new { code = "DETAIL_NAVIGATION_UNEXPECTED", message = "岗位详情页发生跳转；请检查登录或平台页面后再继续。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.detail" } }, "browser.snapshot");

                        async Task<string> ReadText(string selector)
                        {
                            try { var locator = page.Locator(selector).First; return await locator.IsVisibleAsync() ? (await locator.InnerTextAsync()).Trim() : ""; }
                            catch { return ""; }
                        }
                        job.Title = await ReadText("h3.summary-plane__title") is { Length: > 0 } title ? title : job.Title;
                        job.CompanyName = await ReadText("a.company__title") is { Length: > 0 } company ? company : job.CompanyName;
                        job.Salary = await ReadText("span.summary-plane__salary") is { Length: > 0 } salary ? salary : job.Salary;
                        job.Location = await ReadText("ul.summary-plane__info");
                        job.Description = await ReadText("div.job-description__content");
                        if (string.IsNullOrWhiteSpace(job.Description))
                            job.Description = await ReadText("div.describtion__detail-content");
                        _applicationWorkflowStore.SaveJob(job);
                        var applyButton = await GetZhilianApplyButtonAsync(page);
                        var canApply = await applyButton.CountAsync() == 1;
                        return Reply("SUCCESS", new
                        {
                            jobId = job.Id, sourceId = job.SourceId, title = job.Title, company = job.CompanyName,
                            salary = job.Salary, location = job.Location, url = job.Url,
                            description = job.Description, canPrepareApplication = canApply,
                            page = await SnapshotControlPageAsync(page)
                        }, null, "application.decide", "application.prepare", "browser.snapshot", "application.status");
                    }

                    case "application.decide":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        var decision = ReadString(arguments, "decision")?.Trim().ToLowerInvariant();
                        var reason = ReadString(arguments, "reason")?.Trim();
                        if (string.IsNullOrWhiteSpace(jobId) || decision is not ("apply" or "skip" or "pending"))
                            return Fail("INVALID_ARGUMENT", "application.decide 需要 jobId，decision 只能是 apply、skip 或 pending。");
                        var job = _applicationWorkflowStore.GetJob(jobId);
                        if (job == null) return Fail("JOB_NOT_FOUND", "未找到岗位；请重新搜索并使用返回的 jobId。", false);
                        if (_applicationWorkflowStore.IsRecordedSubmitted(jobId)) return Fail("ALREADY_SUBMITTED", "岗位已成功提交，不能修改筛选决策。", false);
                        if (_applicationWorkflowStore.FindActiveApplication(jobId) != null) return Fail("APPLICATION_IN_PROGRESS", "该岗位已有准备中、待确认或待核实的申请；请先查询 application.status。", false);
                        job.Decision = decision;
                        job.DecisionReason = string.IsNullOrWhiteSpace(reason) ? null : reason[..Math.Min(reason.Length, 1000)];
                        job.DecisionAt = DateTimeOffset.UtcNow;
                        _applicationWorkflowStore.SaveJob(job);
                        return Reply("SUCCESS", new { jobId, decision = job.Decision, reason = job.DecisionReason, decidedAt = job.DecisionAt }, null,
                            decision == "apply" ? new[] { "jobs.detail", "application.prepare", "application.status" } : new[] { "jobs.search", "jobs.detail", "application.decide" });
                    }

                    case "application.prepare":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        if (string.IsNullOrWhiteSpace(jobId)) return Fail("INVALID_ARGUMENT", "application.prepare 必须提供 jobId。");
                        var job = _applicationWorkflowStore.GetJob(jobId);
                        if (job == null) return Fail("JOB_NOT_FOUND", "未找到该岗位；请重新搜索并使用返回的 jobId。", false);
                        if (job.SourceId != "zhilian") return Fail("UNSUPPORTED_ACTION", "当前只接入智联招聘的正式简历投递动作。", false);
                        if (job.Decision != "apply") return Fail("DECISION_REQUIRED", "请先调用 application.decide 将该岗位标记为 apply；该决策本身不会投递。", false);
                        if (_applicationWorkflowStore.IsRecordedSubmitted(jobId)) return Fail("ALREADY_SUBMITTED", "该岗位已有本地成功记录，禁止重复投递。", false);
                        var existing = _applicationWorkflowStore.FindActiveApplication(jobId);
                        if (existing?.State == "WAITING_CONFIRM" && existing.ExpiresAt <= DateTimeOffset.UtcNow)
                        {
                            existing.State = "EXPIRED";
                            _applicationWorkflowStore.SaveApplication(existing);
                            existing = null;
                        }
                        if (existing != null)
                            return Reply(existing.State == "WAITING_CONFIRM" ? "WAITING_CONFIRM" : existing.State == "APPROVED" ? "SUCCESS" : "NEEDS_HUMAN",
                                new { applicationId = existing.ApplicationId, jobId, state = existing.State, expiresAt = existing.ExpiresAt }, null,
                                existing.State == "WAITING_CONFIRM" ? new[] { "application.status" } : new[] { "application.status" });

                        controlStage = "application.locate_target";
                        await PlaywrightUtil.InitAsync();
                        var page = PlaywrightUtil.GetPageObject();
                        var platform = ResolvePlatform(job.SourceId)!.Value;
                        var authState = await GetAuthStateAsync(page, platform);
                        if (authState != "AUTHENTICATED") return Reply("NEEDS_HUMAN", new { jobId, authState },
                            new { code = authState == "NEEDS_LOGIN" ? "LOGIN_REQUIRED" : "AUTH_NOT_CONFIRMED", message = "智联登录状态未能明确确认；请在 WPF 完成登录并重试。", retryable = false, recoveryActions = new[] { "auth.login.start", "auth.status", "browser.snapshot" } }, "auth.login.start", "auth.status");

                        // 优先在当前搜索结果中定位岗位；只有准备阶段可以切换到独立详情页。
                        var target = await PrepareZhilianTargetAsync(page, job);
                        if (target == null)
                            return Reply("NEEDS_HUMAN", new { jobId, page = await SnapshotControlPageAsync(page) },
                                new { code = "APPLY_TARGET_UNVERIFIED", message = "无法核对目标岗位及唯一可用的投递按钮；未准备申请。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } }, "browser.snapshot", "jobs.search");

                        var (button, surface) = target.Value;
                        if (await GetAuthStateAsync(page, platform) != "AUTHENTICATED")
                            return Fail("AUTH_NOT_CONFIRMED", "目标页面登录状态未确认；未准备申请。", false);

                        var repository = _dataManager?.GetRepository();
                        if (repository == null) return Fail("PERSISTENCE_UNAVAILABLE", "无法访问投递记录数据库，已停止准备。", true);
                        var platformId = await repository.GetOrCreatePlatformIdAsync("智联招聘");
                        if (await repository.IsJobAppliedAsync(platformId, job.Url) ||
                            (!string.IsNullOrWhiteSpace(job.CompanyName) && await repository.IsJobAppliedByNameAsync(platformId, job.CompanyName, job.Title)))
                            return Fail("ALREADY_SUBMITTED", "数据库中已有该岗位或同公司同职位的投递记录，禁止重复投递。", false);

                        var requestsAutonomousGrant = arguments.TryGetProperty("useAutonomousGrant", out var grantOption)
                            && grantOption.ValueKind == JsonValueKind.True;
                        AutonomousApplyGrant? grant = null;
                        if (requestsAutonomousGrant)
                        {
                            if (requestedSession != _controlSessionId)
                                return Fail("SESSION_REQUIRED", "自主投递请求必须带上当前 app.status 返回的 sessionId。");

                            lock (_autonomousApplyLock)
                                grant = GetActiveAutonomousApplyGrant();
                            if (grant == null)
                                return Fail("AUTONOMOUS_GRANT_REQUIRED", "请先在 WPF 开启 AI 自主投递授权，或改用逐条审核。");
                        }

                        var application = new StoredApplication
                        {
                            ApplicationId = $"app_{Guid.NewGuid():N}", JobId = jobId, SourceId = job.SourceId,
                            ResumeId = "platform_default", Action = "zhilian.submit_resume",
                            State = grant == null ? "WAITING_CONFIRM" : "APPROVED",
                            AutonomousGrantId = grant?.Id, ApprovedAt = grant == null ? null : DateTimeOffset.UtcNow,
                            PreparedUrl = SafePageUrl(page.Url)!, PreparedSurface = surface,
                            PreparedPageTitle = await page.TitleAsync(), PreparedButtonText = (await button.First.InnerTextAsync()).Trim(),
                            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15)
                        };
                        _applicationWorkflowStore.CreateApplication(application);
                        if (grant != null)
                        {
                            AppendLog($"AI 自主投递已准备：{job.CompanyName} - {job.Title}");
                            return Reply("SUCCESS", new
                            {
                                applicationId = application.ApplicationId, jobId, state = application.State,
                                surface, approvalMode = "autonomous", expiresAt = application.ExpiresAt
                            }, null, "application.submit", "application.status");
                        }

                        var safePreview = $"{job.Title}\n{job.CompanyName}\n{job.Salary}\n{job.Location}\n\n{job.Description}";
                        if (safePreview.Length > 5000) safePreview = safePreview[..5000] + "…";
                        await Dispatcher.InvokeAsync(() =>
                        {
                            var review = new ApplicationReviewWindow(job.Title, job.CompanyName, "智联招聘",
                                "点击“立即投递”，向企业提交智联账号当前默认在线简历。",
                                "智联账号当前默认在线简历（不是本地简历文件）", job.Url, safePreview, approved =>
                                {
                                    var stillValid = application.ExpiresAt > DateTimeOffset.UtcNow;
                                    application.State = approved && stillValid ? "APPROVED" : approved ? "EXPIRED" : "CANCELLED";
                                    application.ApprovedAt = approved && stillValid ? DateTimeOffset.UtcNow : null;
                                    _applicationWorkflowStore.SaveApplication(application);
                                    AppendLog(approved && stillValid ? $"用户已批准岗位投递准备：{job.CompanyName} - {job.Title}" : approved ? "岗位确认窗口已过期；未授予提交权限。" : $"用户取消岗位投递：{job.CompanyName} - {job.Title}");
                                }) { Owner = this };
                            _applicationReviewWindows[application.ApplicationId] = review;
                            review.Closed += (_, _) => _applicationReviewWindows.Remove(application.ApplicationId);
                            review.Show();
                        });
                        return Reply("WAITING_CONFIRM", new
                        {
                            applicationId = application.ApplicationId, jobId, state = application.State,
                            action = application.Action, surface = application.PreparedSurface, resume = new { source = "zhilian_account", selection = "platform_default" },
                            expiresAt = application.ExpiresAt, reviewWindow = "WPF 用户确认窗口已打开"
                        }, null, "application.status");
                    }

                    case "application.status":
                    {
                        var applicationId = ReadString(arguments, "applicationId")?.Trim();
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        var application = !string.IsNullOrWhiteSpace(applicationId)
                            ? _applicationWorkflowStore.GetApplication(applicationId)
                            : !string.IsNullOrWhiteSpace(jobId) ? _applicationWorkflowStore.FindLatestApplication(jobId) : null;
                        if (application == null) return Fail("APPLICATION_NOT_FOUND", "未找到该申请记录，请先调用 application.prepare。", false);
                        if (application.State == "WAITING_CONFIRM" && application.ExpiresAt <= DateTimeOffset.UtcNow)
                        {
                            application.State = "EXPIRED";
                            _applicationWorkflowStore.SaveApplication(application);
                        }
                        return Reply(application.State == "WAITING_CONFIRM" ? "WAITING_CONFIRM" : application.State is "NEEDS_HUMAN" or "SUBMISSION_UNCERTAIN" ? "NEEDS_HUMAN" : "SUCCESS",
                            new { applicationId = application.ApplicationId, jobId = application.JobId, sourceId = application.SourceId, action = application.Action, surface = application.PreparedSurface, approvalMode = application.AutonomousGrantId == null ? "manual" : "autonomous", state = application.State, createdAt = application.CreatedAt, expiresAt = application.ExpiresAt, approvedAt = application.ApprovedAt, submittedAt = application.SubmittedAt, evidence = application.Evidence, errorCode = application.ErrorCode }, null,
                            application.State == "APPROVED" ? new[] { "application.submit", "application.status" } : new[] { "application.status" });
                    }

                    case "application.submit":
                    {
                        var applicationId = ReadString(arguments, "applicationId")?.Trim();
                        if (string.IsNullOrWhiteSpace(applicationId)) return Fail("INVALID_ARGUMENT", "application.submit 必须提供 applicationId。");
                        var application = _applicationWorkflowStore.GetApplication(applicationId);
                        if (application == null) return Fail("APPLICATION_NOT_FOUND", "未找到申请记录。", false);
                        if (application.State == "SUBMITTED") return Fail("ALREADY_SUBMITTED", "该申请已成功提交，不会重复执行。", false);
                        if (application.State != "APPROVED") return Fail("APPROVAL_REQUIRED", "该申请尚未获得 WPF 审核或临时自主投递授权。", false);
                        if (application.AutonomousGrantId != null && requestedSession != _controlSessionId)
                            return Fail("SESSION_REQUIRED", "自主投递提交必须带上当前 app.status 返回的 sessionId。");
                        if (application.ExpiresAt <= DateTimeOffset.UtcNow)
                        {
                            application.State = "EXPIRED"; _applicationWorkflowStore.SaveApplication(application);
                            return Fail("CONFIRMATION_EXPIRED", "确认已过期，请重新打开岗位并准备申请。", false);
                        }
                        var job = _applicationWorkflowStore.GetJob(application.JobId);
                        if (job?.Decision != "apply")
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "DECISION_CHANGED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = application.JobId },
                                new { code = "DECISION_CHANGED", message = "岗位筛选决策已不再是 apply；未执行提交，请重新核对。", retryable = false, recoveryActions = new[] { "application.status", "application.decide" } }, "application.status", "application.decide");
                        }
                        var page = TryGetCurrentBrowserPage();
                        if (page == null || SafePageUrl(page.Url) != application.PreparedUrl)
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "PAGE_CHANGED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = application.JobId },
                                new { code = "PAGE_CHANGED", message = "批准后页面已变化；未点击投递，请重新核对岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } }, "browser.snapshot");
                        }
                        var platform = ResolvePlatform(application.SourceId)!.Value;
                        if (await GetAuthStateAsync(page, platform) != "AUTHENTICATED")
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "LOGIN_REQUIRED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = application.JobId },
                                new { code = "LOGIN_REQUIRED", message = "登录状态已失效，未点击投递按钮。", retryable = false, recoveryActions = new[] { "auth.login.start", "application.status" } }, "auth.login.start", "application.status");
                        }
                        var repository = _dataManager?.GetRepository();
                        if (repository == null) return Fail("PERSISTENCE_UNAVAILABLE", "无法检查重复投递记录，已停止操作。", false);
                        var platformId = await repository.GetOrCreatePlatformIdAsync("智联招聘");
                        if (await repository.IsJobAppliedAsync(platformId, job.Url) ||
                            (!string.IsNullOrWhiteSpace(job.CompanyName) && await repository.IsJobAppliedByNameAsync(platformId, job.CompanyName, job.Title)))
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "ALREADY_SUBMITTED"; _applicationWorkflowStore.SaveApplication(application);
                            return Fail("ALREADY_SUBMITTED", "数据库中已存在该岗位的投递记录，未再次提交。", false);
                        }
                        // 提交时只验证审核时的入口，不能重新选岗、跳页或换按钮。
                        var submitButton = application.PreparedSurface == "list_panel"
                            ? await GetVerifiedZhilianPanelButtonAsync(page, job.Url)
                            : SameZhilianJobUrl(page.Url, job.Url) ? await GetZhilianApplyButtonAsync(page) : null;
                        if (submitButton == null || await submitButton.CountAsync() != 1 || !await submitButton.First.IsEnabledAsync() ||
                            (await submitButton.First.InnerTextAsync()).Trim() != application.PreparedButtonText ||
                            await page.TitleAsync() != application.PreparedPageTitle)
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "FORM_CHANGED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId },
                                new { code = "FORM_CHANGED", message = "投递按钮或页面标题与审核时不一致，未提交。", retryable = false, recoveryActions = new[] { "jobs.detail", "application.prepare" } }, "jobs.detail");
                        }

                        var previousPages = page.Context.Pages.ToHashSet();
                        Task clickTask;
                        // 在点击前原子校验与消耗额度。提交结果不明时也不会退还额度。
                        lock (_autonomousApplyLock)
                        {
                            var grant = GetActiveAutonomousApplyGrant();
                            if (application.AutonomousGrantId != null && grant?.Id != application.AutonomousGrantId)
                            {
                                application.State = "EXPIRED";
                                application.ErrorCode = "AUTONOMOUS_GRANT_INACTIVE";
                                _applicationWorkflowStore.SaveApplication(application);
                                return Fail("AUTONOMOUS_GRANT_INACTIVE", "自主投递授权已失效、撤销或额度用尽，未点击投递。");
                            }

                            application.State = "SUBMITTING";
                            _applicationWorkflowStore.SaveApplication(application);
                            if (application.AutonomousGrantId != null && grant != null)
                                _autonomousApplyGrant = grant with { Remaining = grant.Remaining - 1 };
                            clickTask = submitButton.First.ClickAsync();
                        }
                        if (application.AutonomousGrantId != null)
                            Dispatcher.BeginInvoke(RefreshAutonomousApplyButton);
                        try { await clickTask; }
                        catch
                        {
                            application.State = "SUBMISSION_UNCERTAIN"; application.ErrorCode = "SUBMISSION_UNCERTAIN"; _applicationWorkflowStore.SaveApplication(application);
                            RevokeAutonomousApplyOnUncertain(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = job.Id, state = application.State },
                                new { code = "SUBMISSION_UNCERTAIN", message = "点击后连接中断，平台是否收到申请无法确认；请人工核实，禁止直接重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "application.status" } }, "browser.snapshot", "application.status");
                        }

                        // 与 WPF 平台投递共用回执识别。按钮状态变化不能单独作为成功证据。
                        var feedback = await ZhilianSubmissionFeedback.WaitForSuccessAsync(page, previousPages);
                        if (feedback is null)
                        {
                            application.State = "SUBMISSION_UNCERTAIN"; application.ErrorCode = "SUBMISSION_UNCERTAIN"; _applicationWorkflowStore.SaveApplication(application);
                            RevokeAutonomousApplyOnUncertain(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = job.Id, state = application.State },
                                new { code = "SUBMISSION_UNCERTAIN", message = "没有读取到明确的智联成功回执；请核对投递记录，禁止自动重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "application.status" } }, "browser.snapshot", "application.status");
                        }

                        var successText = feedback.Value.Text;
                        application.State = "SUBMITTED"; application.SubmittedAt = DateTimeOffset.UtcNow; application.Evidence = successText;
                        _applicationWorkflowStore.SaveApplication(application);
                        try
                        {
                            await _dataManager!.SaveAppliedJobAsync("智联招聘", new JobsManage.Models.AppliedJobEntry
                            {
                                CompanyName = job.CompanyName, JobName = job.Title, JobUrl = job.Url,
                                Salary = job.Salary, Location = job.Location, RecruiterName = "智联招聘 CLI 投递"
                            });
                        }
                        catch { AppendLog("投递成功回执已保存到 CLI 申请记录，但旧版投递统计库写入失败；请勿重复提交。"); }
                        return Reply("SUCCESS", new { applicationId, jobId = job.Id, state = application.State, submittedAt = application.SubmittedAt, evidence = successText, page = await SnapshotControlPageAsync(page) }, null, "application.status", "jobs.detail");
                    }

                    case "browser.close":
                    {
                        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("confirmClose", out var confirm) || confirm.ValueKind != JsonValueKind.True)
                            return Fail("CONFIRMATION_REQUIRED", "关闭 WPF 浏览器需要 confirmClose=true。");
                        PlaywrightUtil.Close();
                        return Reply("SUCCESS", new { sessionId = _controlSessionId, browserReady = false }, null, "browser.open", "auth.login.start");
                    }

                    case "auth.status":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant();
                        if (!TryResolvePlatform(sourceId, out var platform)) return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        // 本地会话可尝试恢复，已登录状态仍需当前平台页面的证据。
                        var hasSavedSession = PlaywrightUtil.IsCookieValid(platform.CookiePath);
                        var page = TryGetCurrentBrowserPage();
                        if (page == null) return Reply("NEEDS_HUMAN", new { sourceId, authState = "BROWSER_NOT_READY", hasSavedSession, checkedAt = DateTimeOffset.Now },
                            new { code = "BROWSER_NOT_READY", message = "当前 WPF 进程没有可检查的浏览器页面；这不代表账号未登录。请先用 browser.window.status 检查当前 WPF 浏览器状态。", retryable = true, recoveryActions = new[] { "browser.open", "auth.login.start" } },
                            "browser.window.status", "browser.open", "auth.login.start");
                        var state = await GetAuthStateAsync(page, platform);
                        return Reply("SUCCESS", new { sourceId, authState = state, hasSavedSession, checkedAt = DateTimeOffset.Now, pageUrl = SafePageUrl(page.Url) }, null,
                            state == "AUTHENTICATED" ? new[] { "jobs.search", "jobs.detail", "application.decide", "application.prepare", "application.status", "browser.snapshot" } : new[] { "auth.login.start", "browser.snapshot" });
                    }

                    case "auth.login.start":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant();
                        if (!TryResolvePlatform(sourceId, out var platform)) return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        // 优先复用当前页面已验证的会话，避免把已登录用户带回登录页。
                        var currentPage = TryGetCurrentBrowserPage();
                        if (currentPage != null && await GetAuthStateAsync(currentPage, platform) == "AUTHENTICATED")
                            return Authenticated(currentPage, "active");

                        // 重启后由 WPF 自行还原保存的会话，再访问平台核验，CLI 只收到验证结果。
                        if (PlaywrightUtil.IsCookieValid(platform.CookiePath))
                        {
                            controlStage = "auth.restore_saved_session";
                            await PlaywrightUtil.InitAsync();
                            var restorePage = PlaywrightUtil.GetPageObject();
                            await PlaywrightUtil.LoadCookies(platform.CookiePath);
                            await restorePage.GotoAsync(platform.HomeUrl, new()
                            {
                                WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                                Timeout = 15000
                            });
                            var deadline = System.Diagnostics.Stopwatch.StartNew();
                            do
                            {
                                if (await GetAuthStateAsync(restorePage, platform) == "AUTHENTICATED")
                                {
                                    await PlaywrightUtil.SaveCookies(platform.CookiePath, restorePage, platform.Host);
                                    return Authenticated(restorePage, "restored");
                                }
                                await Task.Delay(250);
                            } while (deadline.Elapsed < TimeSpan.FromSeconds(3));
                        }

                        controlStage = "auth.open_manual_login";
                        var loginPage = await PlaywrightUtil.OpenBrowserForLogin(platform.LoginUrl, platform.CookiePath, diagnosticLog: message =>
                            Dispatcher.BeginInvoke(() => AppendLog(message)), loadSavedCookies: false);
                        _ = Task.Run(async () =>
                        {
                            var authenticated = await PlaywrightUtil.WaitForLogin(loginPage, platform.CookiePath, platform.Host, platform.AuthSelector);
                            if (authenticated) Dispatcher.BeginInvoke(() => AppendLog($"{platform.DisplayName} 登录已通过页面标志确认，已保存该平台 Cookie。"));
                        });
                        return Reply("NEEDS_HUMAN", new { sessionId = _controlSessionId, sourceId, authState = "WAITING_USER", loginPageUrl = SafePageUrl(loginPage.Url) },
                            new { code = "USER_ACTION_REQUIRED", message = "请在 WPF 打开的浏览器中完成登录；CLI 不接收账号密码或验证码。", retryable = false, recoveryActions = new[] { "auth.status", "browser.snapshot" } },
                            "auth.status", "browser.snapshot", "browser.close");

                        object Authenticated(Microsoft.Playwright.IPage page, string sessionSource) =>
                            Reply("SUCCESS", new { sessionId = _controlSessionId, sourceId, authState = "AUTHENTICATED", sessionSource, pageUrl = SafePageUrl(page.Url) }, null,
                                "auth.status", "browser.snapshot", "jobs.search", "jobs.detail", "application.status");
                    }

                    default:
                        return Fail("UNKNOWN_OPERATION", "未知 operation；请先查询 capabilities。");
                }
            }
            catch (Exception ex)
            {
                var exceptionType = ex.GetType().Name;
                AppendLog($"CLI operation {operation} failed at {controlStage} ({exceptionType}); exception details suppressed.");
                return Reply("FAILED", null,
                    new { code = "OPERATION_FAILED", message = "控制操作失败；请在 WPF 查看脱敏日志。", exceptionType, stage = controlStage, retryable = true, recoveryActions = Array.Empty<string>() });
            }
        }

        private static (string Host, string LoginUrl, string HomeUrl, string CookiePath, string AuthSelector, string DisplayName)? ResolvePlatform(string? sourceId) => sourceId switch
        {
            "boss" => ("zhipin.com", "https://www.zhipin.com/", "https://www.zhipin.com/", "Data/boss_cookie.json", "a[href*='/web/boss/chat'], a[href*='/web/boss/recommend'], .nav-figure", "BOSS直聘"),
            "zhilian" => ("zhaopin.com", "https://passport.zhaopin.com/login", "https://www.zhaopin.com/", "Data/zhilian_cookie.json", SearchSelectors.LoadLoginIndicator("zhilian"), "智联招聘"),
            "job51" => ("51job.com", "https://login.51job.com/login.php?lang=c&url=https%3A%2F%2Fwww.51job.com%2F", "https://www.51job.com/", "Data/job51_cookie.json", "a:has-text('在线简历')", "前程无忧"),
            _ => null
        };

        private static bool TryResolvePlatform(string? sourceId, out (string Host, string LoginUrl, string HomeUrl, string CookiePath, string AuthSelector, string DisplayName) platform)
        {
            var value = ResolvePlatform(sourceId);
            platform = value.GetValueOrDefault();
            return value.HasValue;
        }

        private static bool IsPlatformHost(string expectedHost, string actualHost) =>
            actualHost.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) ||
            actualHost.EndsWith("." + expectedHost, StringComparison.OrdinalIgnoreCase);

        private static string GetSourceId(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.EndsWith("zhipin.com", StringComparison.OrdinalIgnoreCase) ? "boss" :
            Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Host.EndsWith("zhaopin.com", StringComparison.OrdinalIgnoreCase) ? "zhilian" :
            Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Host.EndsWith("51job.com", StringComparison.OrdinalIgnoreCase) ? "job51" : "unknown";

        private static string? SafePageUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Path) : url;

        private static Microsoft.Playwright.IPage? TryGetCurrentBrowserPage()
        {
            try { return PlaywrightUtil.IsReady ? PlaywrightUtil.GetPageObject() : null; }
            catch { return null; }
        }

        private static async Task<object> GetBrowserWindowStatus()
        {
            var runtime = PlaywrightUtil.GetRuntimeStatus();
            var page = TryGetCurrentBrowserPage();
            string? title = null;
            string? url = runtime.CurrentPageUrl;
            if (page != null)
            {
                url = page.Url;
                try { title = await page.TitleAsync(); } catch { }
            }
            return new
            {
                ownershipScope = "current_wpf_runtime",
                controllerInitialized = runtime.ControllerInitialized,
                playwrightConnected = runtime.BrowserProcessConnected,
                browserProcessRunning = runtime.BrowserProcessConnected || runtime.OwnedBrowserProcessCount > 0,
                windowOpen = runtime.OwnedBrowserWindowCount > 0 || (runtime.BrowserProcessConnected && runtime.PageCount > 0),
                ownedChromiumProcessCount = runtime.OwnedBrowserProcessCount,
                visibleWindowCount = runtime.OwnedBrowserWindowCount,
                pageOpen = runtime.PageCount > 0,
                pageCount = runtime.PageCount,
                browserReady = page != null,
                url = url == null ? null : SafePageUrl(url),
                title,
                sourceId = url == null ? null : GetSourceId(url),
                checkedAt = DateTimeOffset.Now
            };
        }

        private static async Task<string> GetAuthStateAsync(Microsoft.Playwright.IPage page,
            (string Host, string LoginUrl, string HomeUrl, string CookiePath, string AuthSelector, string DisplayName) platform)
        {
            if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var uri) || !IsPlatformHost(platform.Host, uri.Host)) return "NEEDS_LOGIN";
            if (await PlaywrightUtil.CheckLoginStatus(page, platform.Host, platform.AuthSelector)) return "AUTHENTICATED";
            if (platform.Host.Equals("zhaopin.com", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    // The current Zhaopin header combines several account links into
                    // shared text nodes, so exact GetByText matches can miss a live login.
                    var accountEvidence = await page.EvaluateAsync<bool>("""
                        () => {
                          const text = document.body?.innerText || '';
                          return text.includes('个人中心') && text.includes('账号注销') &&
                                 text.includes('退出');
                        }
                        """);
                    if (accountEvidence) return "AUTHENTICATED";
                }
                catch { }
            }
            if (uri.AbsolutePath.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.Contains("auth", StringComparison.OrdinalIgnoreCase)) return "NEEDS_LOGIN";
            try
            {
                if (await page.GetByText("登录/注册", new Microsoft.Playwright.PageGetByTextOptions { Exact = true }).First.IsVisibleAsync())
                    return "NEEDS_LOGIN";
            }
            catch { }
            return "UNKNOWN";
        }

        /// <summary>根据当前页面选择智联投递入口，并验证目标岗位。</summary>
        private static async Task<(Microsoft.Playwright.ILocator Button, string Surface)?> PrepareZhilianTargetAsync(
            Microsoft.Playwright.IPage page, StoredJob job)
        {
            if (await GetVerifiedZhilianPanelButtonAsync(page, job.Url) is { } selected)
                return (selected, "list_panel");

            var selectors = SearchSelectors.Load("zhilian");
            var listSelector = selectors.GetProperty("resultContainer").GetString();
            var itemSelector = selectors.GetProperty("resultItem").GetString();
            var cards = page.Locator($"{listSelector} {itemSelector}");
            if (!string.IsNullOrWhiteSpace(job.SearchText))
            {
                // 文本仅用于定位候选卡片，投递身份必须由右侧面板的独立岗位链接确认。
                var candidates = new List<Microsoft.Playwright.ILocator>();
                foreach (var card in await cards.AllAsync())
                {
                    var matches = await card.EvaluateAsync<bool>("""
                        (element, expected) => (element.innerText || element.textContent || '')
                          .replace(/\s+/g, ' ').trim().slice(0, 1200) === expected
                        """, job.SearchText);
                    if (matches && await card.IsVisibleAsync())
                        candidates.Add(card);
                }

                if (candidates.Count == 1)
                {
                    await candidates[0].ClickAsync(new() { Timeout = 5000 });
                    for (var attempt = 0; attempt < 10; attempt++)
                    {
                        if (await GetVerifiedZhilianPanelButtonAsync(page, job.Url) is { } panel)
                            return (panel, "list_panel");
                        await Task.Delay(250);
                    }
                }
            }

            // 旧结果页或证据不足时使用已知岗位链接。跳转后重新核对 URL 和按钮。
            if (!SameZhilianJobUrl(page.Url, job.Url))
                await page.GotoAsync(job.Url, new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
            if (!SameZhilianJobUrl(page.Url, job.Url))
                return null;

            var button = await GetZhilianApplyButtonAsync(page);
            try { await button.First.WaitForAsync(new() { Timeout = 5000 }); }
            catch (TimeoutException) { return null; }
            return await button.CountAsync() == 1 && await button.First.IsEnabledAsync() ? (button, "detail_page") : null;
        }

        /// <summary>从同一个右侧面板读取岗位链接和投递按钮，避免用整个页面的链接或按钮推断。</summary>
        private static async Task<Microsoft.Playwright.ILocator?> GetVerifiedZhilianPanelButtonAsync(
            Microsoft.Playwright.IPage page, string jobUrl)
        {
            if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var pageUri) ||
                !IsPlatformHost("zhaopin.com", pageUri.Host) || IsZhilianJobDetailUrl(pageUri))
                return null;

            var selectors = SearchSelectors.Load("zhilian");
            var listSelector = selectors.GetProperty("resultContainer").GetString()!;
            var list = page.Locator(listSelector);
            var description = page.Locator(".job-description__content:visible");
            if (await list.CountAsync() != 1 || await description.CountAsync() != 1)
                return null;

            var panel = description;
            for (var depth = 0; depth < 7; depth++)
            {
                // 到达包含搜索列表的祖先后，已超出右侧详情面板的范围。
                if (await panel.Locator(listSelector).CountAsync() != 0)
                    return null;
                var button = panel.Locator("button.a-button.job-detail-summary__apply:visible, button:has-text('立即投递'):visible");
                var urls = await panel.Locator("a[href*='/jobdetail/'],a[href*='/job_detail/']")
                    .EvaluateAllAsync<string[]>("links => links.map(link => link.href)");
                if (await button.CountAsync() == 1 && urls.Length != 0 && urls.All(url => SameZhilianJobUrl(url, jobUrl)))
                    return await button.First.IsEnabledAsync() ? button : null;

                panel = panel.Locator("xpath=..");
                if (await panel.CountAsync() != 1)
                    return null;
            }

            return null;
        }

        private static async Task<Microsoft.Playwright.ILocator> GetZhilianApplyButtonAsync(Microsoft.Playwright.IPage page)
        {
            var platformButton = page.Locator("button.a-button.job-detail-summary__apply:visible");
            if (await platformButton.CountAsync() > 0) return platformButton;
            return page.Locator("button:has-text('立即投递'):visible");
        }

        private static async Task<string> GetZhilianJobLinkFingerprintAsync(Microsoft.Playwright.IPage page, string cardSelector, string? fallbackSelector) =>
            await page.EvaluateAsync<string>("""
                ({ cardSelector, fallbackSelector }) => {
                  const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                  const cards = Array.from(document.querySelectorAll(cardSelector));
                  if (cards.length) return JSON.stringify(cards.map(card => [
                    card.getAttribute('data-job-id') || card.getAttribute('data-id') || '', norm(card.innerText || card.textContent)
                  ]));
                  return JSON.stringify(Array.from(document.querySelectorAll(fallbackSelector))
                    .map(a => [new URL(a.getAttribute('href'), location.href).href, norm(a.innerText || a.textContent)])
                    .filter(([href, title]) => title && /^https?:$/.test(new URL(href).protocol)));
                }
                """, new { cardSelector, fallbackSelector });

        private static async Task<string> GetSelectedZhilianJobUrlAsync(Microsoft.Playwright.IPage page) =>
            await page.EvaluateAsync<string>("""
                () => {
                  const detail=document.querySelector('.job-description__content');
                  const roots=[detail, detail?.parentElement, document];
                  for(const root of roots) {
                    if(!root)continue;
                    const anchors=Array.from(root.querySelectorAll("a[href*='/jobdetail/'],a[href*='/job_detail/']"));
                    for(const anchor of anchors) {
                      try {
                        const url=new URL(anchor.getAttribute('href'),location.href);
                        if(/(^|\.)zhaopin\.com$/i.test(url.hostname)&&/(^|\/)(jobdetail|job_detail)\//i.test(url.pathname))return url.href;
                      } catch {}
                    }
                  }
                  return '';
                }
                """);

        private static bool SameZhilianJobUrl(string? left, string? right)
        {
            if (!Uri.TryCreate(left, UriKind.Absolute, out var leftUri) || !Uri.TryCreate(right, UriKind.Absolute, out var rightUri))
                return false;
            return leftUri.Host.Equals(rightUri.Host, StringComparison.OrdinalIgnoreCase) &&
                   leftUri.AbsolutePath.Equals(rightUri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<bool> ClickUniqueVisibleTextAsync(Microsoft.Playwright.IPage page, string text)
        {
            var matches = page.GetByText(text, new Microsoft.Playwright.PageGetByTextOptions { Exact = true });
            var visible = new List<Microsoft.Playwright.ILocator>();
            var count = await matches.CountAsync();
            for (var i = 0; i < count; i++)
            {
                var item = matches.Nth(i);
                if (await item.IsVisibleAsync()) visible.Add(item);
            }
            if (visible.Count != 1) return false;
            await visible[0].ClickAsync(new Microsoft.Playwright.LocatorClickOptions { Force = true });
            return true;
        }

        private static bool IsZhilianJobDetailUrl(Uri uri) =>
            IsPlatformHost("zhaopin.com", uri.Host) &&
            System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath, @"(?:^|/)(?:jobdetail|job_detail)/",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static async Task<object> SnapshotControlPageAsync(Microsoft.Playwright.IPage page)
        {
            var bodyText = await page.Locator("body").EvaluateAsync<string>(
                "e=>{const c=e.cloneNode(true);c.querySelectorAll('input,textarea,select,script,style,[contenteditable=true]').forEach(n=>n.remove());return c.innerText||c.textContent||''}");
            var text = bodyText.Length > 16000 ? bodyText[..16000] : bodyText;
            var fields = await page.Locator("input,textarea,select,[contenteditable=true]").EvaluateAllAsync<JsonElement>(
                "els=>els.map(e=>({tag:e.tagName,type:e.type||'',name:e.name||'',id:e.id||'',placeholder:e.getAttribute('placeholder')||'',required:e.required||false}))");
            var safeFields = fields.EnumerateArray().Where(field => field.GetProperty("type").GetString() is not ("password" or "hidden")).ToArray();
            var jobLinks = await page.EvaluateAsync<JsonElement>("""
                () => Array.from(document.querySelectorAll("a[href*='/jobdetail/'],a[href*='/job_detail/']"))
                  .map(a => ({ url: new URL(a.getAttribute('href'), location.href).href,
                    title: (a.innerText || a.textContent || '').replace(/\s+/g, ' ').trim() }))
                  .filter(x => x.title && x.title.length <= 160)
                  .slice(0, 20)
                """);
            var jobCards = await page.EvaluateAsync<JsonElement>("""
                () => Array.from(document.querySelectorAll('.job-list-panel .job-card')).slice(0, 30).map((card, index) => {
                  const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                  const title = card.querySelector('.job-card__title,[class*="job-title"],[class*="position-name"],h1,h2,h3');
                  const anchor = card.querySelector("a[href*='/jobdetail/'],a[href*='/job_detail/']");
                  return { index, title: norm(title?.innerText || title?.textContent) || norm((card.innerText || '').split('\n')[0]),
                    text: norm(card.innerText || card.textContent).slice(0, 1200),
                    url: anchor?.href || card.getAttribute('data-url') || card.getAttribute('data-href') || '' };
                }).filter(card => card.title)
                """);
            var selectedJobDescription = await page.EvaluateAsync<string>("""
                () => (document.querySelector('.job-description__content')?.innerText || '').trim().slice(0, 10000)
                """);
            return new { url = SafePageUrl(page.Url), title = await page.TitleAsync(), text, truncated = bodyText.Length > text.Length, fields = safeFields, jobLinks, jobCards, selectedJobDescription };
        }

        // 登录相关方法
        private async void CheckLoginStatusOnStartup()
        {
            try
            {
                var bossCookiePath = "Data/boss_cookie.json";
                var zhilianCookiePath = "Data/zhilian_cookie.json";
                var job51CookiePath = "Data/job51_cookie.json";

                bool hasBossCookie = PlaywrightUtil.IsCookieValid(bossCookiePath);
                bool hasZhilianCookie = PlaywrightUtil.IsCookieValid(zhilianCookiePath);
                bool hasJob51Cookie = PlaywrightUtil.IsCookieValid(job51CookiePath);

                if (hasBossCookie || hasZhilianCookie || hasJob51Cookie)
                {
                    // Cookie 文件存在时允许启动（平台有效性由运行时再验证）。
                    // 同步 IsLoggedIn，避免取消收尾 finally 将按钮重新禁用。
                    UpdateLoginStatus(true, "Cookie待验证");
                    if (hasBossCookie)
                    {
                        AppendLog("检测到Boss直聘未过期Cookie；是否仍可登录需由平台验证");
                    }
                    if (hasZhilianCookie)
                    {
                        AppendLog("检测到智联招聘未过期Cookie；是否仍可登录需由平台验证");
                    }
                    if (hasJob51Cookie)
                    {
                        AppendLog("检测到前程无忧未过期Cookie；是否仍可登录需由平台验证");
                    }
                    _viewModel.IsStartEnabled = true;
                }
                else
                {
                    UpdateLoginStatus(false, "未登录");
                    AppendLog("未检测到有效Cookie，请先登录");
                    _viewModel.IsStartEnabled = false;
                }
            }
            catch (Exception ex)
            {
                AppendLog($"检查登录状态失败: {ex.Message}");
                UpdateLoginStatus(false, "检查失败");
            }
        }

        private async void btnLogin_Click(object sender, RoutedEventArgs e)
        {
            rbBoss.IsChecked = true;
            try
            {
                AppendLog("正在初始化浏览器...");
                UpdateStatus("状态：初始化浏览器");

                // 初始化Playwright
                await PlaywrightUtil.InitAsync();

                AppendLog("正在打开Boss直聘网站...");
                UpdateStatus("状态：打开网站");

                var bossUrl = "https://www.zhipin.com/";
                var cookiePath = "Data/boss_cookie.json";

                // 打开浏览器等待用户登录
                AppendLog("本次手动登录不加载磁盘中的BOSS Cookie");
                var loginPage = await PlaywrightUtil.OpenBrowserForLogin(bossUrl, cookiePath, diagnosticLog: message =>
                    Dispatcher.Invoke(() => AppendLog(message)), loadSavedCookies: false);

                AppendLog("BOSS直聘首页已打开，请点击页面上的“登录/注册”完成登录");
                AppendLog("登录完成后，系统会自动保存Cookie");
                UpdateStatus("状态：等待登录");

                // 在新的线程中等待用户登录
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                            loginPage, cookiePath, "zhipin.com",
                            "a[href*='/web/boss/chat'], a[href*='/web/boss/recommend'], .nav-figure");

                        Dispatcher.Invoke(() =>
                        {
                            UpdateLoginStatus(loginConfirmed, loginConfirmed ? "已登录" : "未确认登录");
                            _viewModel.IsStartEnabled = loginConfirmed;
                            if (loginConfirmed)
                            {
                                AppendLog("确认BOSS已登录，Cookie已保存");
                                UpdateStatus("状态：登录成功");
                            }
                            else
                            {
                                AppendLog("未检测到BOSS登录成功标志，未保存Cookie；请检查浏览器页面");
                                UpdateStatus("状态：未确认登录");
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            AppendLog($"等待登录失败: {ex.Message}");
                            UpdateStatus("状态：登录失败");
                        });
                    }
                });

            }
            catch (Exception ex)
            {
                AppendLog($"登录过程出错: {ex.Message}");
                UpdateStatus("状态：出错");
            }
        }

        private async void btnLoginZhilian_Click(object sender, RoutedEventArgs e)
        {
            rbZhilian.IsChecked = true;
            try
            {
                AppendLog("正在初始化浏览器...");
                UpdateStatus("状态：初始化浏览器");

                // 初始化Playwright
                await PlaywrightUtil.InitAsync();

                AppendLog("正在打开智联招聘网站...");
                UpdateStatus("状态：打开网站");

                var loginIndicator = SearchSelectors.LoadLoginIndicator("zhilian");
                var zhilianUrl = "https://passport.zhaopin.com/login";
                var cookiePath = "Data/zhilian_cookie.json";

                // 本地存在未过期 Cookie 时先加载并访问智联首页验证，
                // 验证通过就保留当前会话，不再跳到登录页。
                if (PlaywrightUtil.IsCookieValid(cookiePath))
                {
                    AppendLog("检测到未过期的智联招聘Cookie，正在验证登录状态...");
                    try
                    {
                        var existingPage = PlaywrightUtil.GetPageObject();
                        await PlaywrightUtil.LoadCookies(cookiePath);
                        await existingPage.GotoAsync("https://www.zhaopin.com/", new Microsoft.Playwright.PageGotoOptions
                        {
                            WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                            Timeout = 30000
                        });

                        if (await PlaywrightUtil.CheckLoginStatus(existingPage, "zhaopin.com", loginIndicator))
                        {
                            await PlaywrightUtil.SaveCookies(cookiePath, existingPage, "zhaopin.com");
                            UpdateLoginStatus(true, "已登录");
                            _viewModel.IsStartEnabled = true;
                            AppendLog("智联招聘Cookie验证通过，已保持登录，不打开登录页面");
                            UpdateStatus("状态：登录成功");
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "智联招聘本地Cookie验证失败，将转为手动登录");
                    }

                    AppendLog("本地Cookie未通过智联招聘登录验证，转到登录页面重新登录");
                }

                // 打开浏览器等待用户登录
                var loginPage = await PlaywrightUtil.OpenBrowserForLogin(zhilianUrl, cookiePath, diagnosticLog: message =>
                    Dispatcher.Invoke(() => AppendLog(message)), loadSavedCookies: false);

                AppendLog($"智联登录页面已导航到：{new Uri(PlaywrightUtil.GetPageObject().Url).GetLeftPart(UriPartial.Path)}");

                AppendLog("浏览器已打开，请在浏览器中手动登录智联招聘");
                AppendLog("登录完成后，系统会自动保存Cookie");
                UpdateStatus("状态：等待登录");

                // 在新的线程中等待用户登录
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                            loginPage, cookiePath, "zhaopin.com", loginIndicator);

                        Dispatcher.Invoke(() =>
                        {
                            UpdateLoginStatus(loginConfirmed, loginConfirmed ? "已登录" : "未确认登录");
                            _viewModel.IsStartEnabled = loginConfirmed;
                            if (loginConfirmed)
                            {
                                AppendLog("确认智联招聘已登录，平台Cookie已保存");
                                UpdateStatus("状态：登录成功");
                            }
                            else
                            {
                                AppendLog("未检测到智联招聘登录后标志，未保存Cookie；请确认登录页面仍打开");
                                UpdateStatus("状态：未确认登录");
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            AppendLog($"等待登录失败: {ex.Message}");
                            UpdateStatus("状态：登录失败");
                        });
                    }
                });

            }
            catch (Exception ex)
            {
                AppendLog($"登录过程出错: {ex.Message}");
                UpdateStatus("状态：出错");
            }
        }

        private async void btnLoginJob51_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                AppendLog("正在初始化浏览器...");
                UpdateStatus("状态：初始化浏览器");

                // 初始化Playwright
                await PlaywrightUtil.InitAsync();

                AppendLog("正在打开前程无忧网站...");
                UpdateStatus("状态：打开网站");

                var job51Url = "https://login.51job.com/login.php?lang=c&url=https%3A%2F%2Fwww.51job.com%2F";
                var cookiePath = "Data/job51_cookie.json";

                // 本地存在未过期 Cookie 时先加载并访问前程无忧工作台验证，
                // 验证成功就保留当前会话，不再跳到登录页。
                if (PlaywrightUtil.IsCookieValid(cookiePath))
                {
                    AppendLog("检测到未过期的前程无忧Cookie，正在验证登录状态...");
                    try
                    {
                        var existingPage = PlaywrightUtil.GetPageObject();
                        await PlaywrightUtil.LoadCookies(cookiePath);
                        await existingPage.GotoAsync("https://we.51job.com/pc/search", new Microsoft.Playwright.PageGotoOptions
                        {
                            WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                            Timeout = 30000
                        });

                        if (await PlaywrightUtil.CheckLoginStatus(existingPage, "51job.com", "a:has-text('在线简历')"))
                        {
                            await PlaywrightUtil.SaveCookies(cookiePath, existingPage, "51job.com");
                            UpdateLoginStatus(true, "已登录");
                            _viewModel.IsStartEnabled = true;
                            AppendLog("前程无忧Cookie验证通过，已保持登录，不打开登录页面");
                            UpdateStatus("状态：登录成功");
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "前程无忧本地Cookie验证失败，将转为手动登录");
                    }

                    AppendLog("本地Cookie未通过前程无忧登录验证，转到登录页面重新登录");
                }

                // 打开浏览器等待用户登录
                var loginPage = await PlaywrightUtil.OpenBrowserForLogin(job51Url, cookiePath, diagnosticLog: message =>
                    Dispatcher.Invoke(() => AppendLog(message)), loadSavedCookies: false);

                AppendLog("浏览器已打开，请在浏览器中手动登录前程无忧");
                AppendLog("登录完成后，系统会自动保存Cookie");
                UpdateStatus("状态：等待登录");

                // 在新的线程中等待用户登录
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var loginConfirmed = await PlaywrightUtil.WaitForLogin(
                            loginPage, cookiePath, "51job.com", "a:has-text('在线简历')");

                        Dispatcher.Invoke(() =>
                        {
                            UpdateLoginStatus(loginConfirmed, loginConfirmed ? "已登录" : "未确认登录");
                            _viewModel.IsStartEnabled = loginConfirmed;
                            if (loginConfirmed)
                            {
                                AppendLog("确认前程无忧已登录，平台Cookie已保存");
                                UpdateStatus("状态：登录成功");
                            }
                            else
                            {
                                AppendLog("未检测到前程无忧登录后标志，未保存Cookie；请确认登录页面仍打开");
                                UpdateStatus("状态：未确认登录");
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            AppendLog($"等待登录失败: {ex.Message}");
                            UpdateStatus("状态：登录失败");
                        });
                    }
                });

            }
            catch (Exception ex)
            {
                AppendLog($"登录过程出错: {ex.Message}");
                UpdateStatus("状态：出错");
            }
        }




    

        private void UpdateLoginStatus(bool isLoggedIn, string statusText)
        {
            Dispatcher.Invoke(() =>
            {
                _viewModel.SetLoginStatus(isLoggedIn, statusText);
            });
        }

        // UI事件处理方法

        private async void btnRefreshStats_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_dataManager == null)
                {
                    AppendLog("数据管理器未初始化");
                    return;
                }

                AppendLog("正在刷新统计信息...");
                var allStats = await _dataManager.GetAllPlatformStatisticsAsync();

                // 更新UI显示
                var details = new StringBuilder();
                details.AppendLine("📊 详细数据统计");
                details.AppendLine("统计时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                details.AppendLine();

                foreach (var stat in allStats)
                {
                    details.AppendLine($"【{stat.PlatformName}】");
                    details.AppendLine($"  已投递职位: {stat.AppliedJobsCount}");
                    details.AppendLine($"  黑名单公司: {stat.BlackCompaniesCount}");
                    details.AppendLine($"  黑名单HR: {stat.BlackRecruitersCount}");
                    details.AppendLine($"  黑名单职位: {stat.BlackJobsCount}");
                    details.AppendLine($"  数据版本: {stat.Version}");
                    details.AppendLine($"  文件大小: {stat.FileSizeFormatted}");
                    details.AppendLine($"  最后更新: {stat.LastUpdated:yyyy-MM-dd HH:mm:ss}");
                    details.AppendLine();

                    _viewModel.SetPlatformStats(stat.PlatformName, stat.AppliedJobsCount, stat.BlackCompaniesCount);
                }

                if (_txtDataDetails != null)
                    _txtDataDetails.Text = details.ToString();
                AppendLog("统计信息刷新完成");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "刷新统计信息失败");
                AppendLog($"刷新统计信息失败: {ex.Message}");
            }
        }


        private void btnResetData_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "⚠️ 警告：此操作将清空所有平台的数据（包括已投递记录和黑名单），且无法恢复！\n\n确定要继续吗？",
                "危险操作确认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                var confirmResult = MessageBox.Show(
                    "请再次确认：您真的要删除所有数据吗？\n建议先进行数据备份。",
                    "最终确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Stop);

                if (confirmResult == MessageBoxResult.Yes)
                {
                    try
                    {
                        // 这里实现数据重置逻辑



                        AppendLog("⚠️ 数据重置功能暂未实现，请手动删除Data目录下的数据文件");
                        MessageBox.Show("数据重置功能暂未实现\n请手动删除Data目录下的数据文件", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "重置数据失败");
                        AppendLog($"重置数据失败: {ex.Message}");
                    }
                }
            }
        }

       




       


        // AI聊天相关事件处理方法
        private async void btnSendChat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var inputBox = FindName("txtChatInput") as System.Windows.Controls.TextBox;
                if (inputBox == null || string.IsNullOrWhiteSpace(inputBox.Text))
                    return;

                var userMessage = inputBox.Text.Trim();
                inputBox.Clear();

                if (_aiChatHelper != null)
                {
                    await _aiChatHelper.SendChatMessageAsync(userMessage);
                }
                else
                {
                    AppendLog("错误：AI聊天助手未初始化");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "发送聊天消息失败");
                AppendLog($"发送聊天消息失败: {ex.Message}");
            }
        }

        private void txtChatInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true;
                btnSendChat_Click(sender, e);
            }
        }

        /// <summary>
        /// 清空聊天输入框
        /// </summary>
        private void ClearChatInput_Click(object sender, RoutedEventArgs e)
        {
            var txtChatInput = FindName("txtChatInput") as System.Windows.Controls.TextBox;
            if (txtChatInput != null)
            {
                txtChatInput.Clear();
                txtChatInput.Focus();
            }
        }

        /// <summary>
        /// 聊天输入框文本变化时自动调整高度
        /// </summary>
        private void txtChatInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is System.Windows.Controls.TextBox textBox)
            {
                // 计算需要的行数
                var lines = textBox.Text.Split("").Length;
                var desiredHeight = Math.Max(80, Math.Min(200, lines * 24 + 16)); // 每行约24px，加上padding
                
                // 只有当高度变化时才设置
                if (Math.Abs(textBox.Height - desiredHeight) > 5)
                {
                    textBox.Height = desiredHeight;
                }
            }
        }

        private void btnQuickQuestion_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is System.Windows.Controls.Button button && button.Tag is string question)
                {
                    var inputBox = FindName("txtChatInput") as System.Windows.Controls.TextBox;
                    if (inputBox != null)
                    {
                        inputBox.Text = question;
                        inputBox.Focus();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "处理快捷问题失败");
            }
        }

        private void btnClearChat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var result = MessageBox.Show("确定要清空所有聊天记录吗？", "确认清空", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes && _aiChatHelper != null)
                {
                    
                    _aiChatHelper.ClearChat();
                    AppendLog("聊天记录已清空");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "清空聊天记录失败");
                AppendLog($"清空聊天记录失败: {ex.Message}");
            }
        }

        private void btnSaveChat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "保存聊天记录",
                    Filter = "文本文件 (*.txt)|*.txt",
                    FileName = $"chat_history_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    // 简单保存聊天记录
                    var sb = new StringBuilder();
                    sb.AppendLine($"聊天记录 - 保存时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    sb.AppendLine(new string('=', 50));
                    
                    if (_aiChatHelper != null)
                    {
                        foreach (var message in _aiChatHelper.ChatMessages)
                        {
                            sb.AppendLine($"[{message.Time}] {message.Role}:");
                            sb.AppendLine(message.Message);
                            sb.AppendLine();
                        }
                    }

                    File.WriteAllText(saveFileDialog.FileName, sb.ToString());
                    AppendLog($"聊天记录已保存: {Path.GetFileName(saveFileDialog.FileName)}");
                    MessageBox.Show("聊天记录保存成功！", "保存完成", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存聊天记录失败");
                AppendLog($"保存聊天记录失败: {ex.Message}");
                MessageBox.Show($"保存聊天记录失败: {ex.Message}", "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

      

        private void InitializeChatInterface()
        {
            try
            {
                // 确保AI聊天助手已创建
                if (_aiChatHelper == null)
                {
                    return;
                }

                // 绑定聊天消息到UI控件
                if (FindName("chatMessagesControl") is System.Windows.Controls.ItemsControl chatControl)
                {
                    chatControl.ItemsSource = _aiChatHelper.ChatMessages;
                    chatControl.Items.Refresh();
                }

                // 设置温度滑块事件
                if (FindName("sliderTemperature") is System.Windows.Controls.Slider tempSlider)
                {
                    tempSlider.ValueChanged += (s, e) =>
                    {
                        if (FindName("lblTemperature") is System.Windows.Controls.TextBlock tempLabel)
                        {
                            tempLabel.Text = e.NewValue.ToString("F1");
                        }
                    };
                }

                AppendLog("AI聊天界面初始化完成");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "初始化AI聊天界面失败");
                AppendLog($"初始化AI聊天界面失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 切换AI角色
        /// </summary>
        /// <param name="newRole">新角色名称</param>
        public void SwitchAIRole(string newRole)
        {
            try
            {
                if (_appConfig == null)
                {
                    AppendLog("配置未加载，无法切换角色");
                    return;
                }

                // 重新创建AI聊天助手
                var repository = _dataManager?.GetRepository();
                if (repository == null)
                {
                    throw new InvalidOperationException("无法获取数据库仓储服务");
                }
                _aiChatHelper = new AIChatHelper(this, _appConfig, repository, newRole);
                
                // 重新初始化界面
                InitializeChatInterface();
                
                AppendLog($"已切换到{newRole}角色");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "切换AI角色失败");
                AppendLog($"切换AI角色失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 角色选择下拉框变更事件
        /// </summary>
        private void CmbChatRole_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            try
            {
                if (sender is System.Windows.Controls.ComboBox comboBox && comboBox.SelectedItem != null)
                {
                    string selectedRole = "求职助手"; // 默认值
                    if (comboBox.SelectedItem is System.Windows.Controls.ComboBoxItem comboBoxItem)
                    {
                        selectedRole = comboBoxItem.Content?.ToString() ?? "求职助手";
                    }
                    else
                    {
                        selectedRole = comboBox.SelectedItem.ToString() ?? "求职助手";
                    }
                    
                    if (!string.IsNullOrEmpty(selectedRole))
                    {
                        SwitchAIRole(selectedRole);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "角色选择变更失败");
                AppendLog($"角色选择变更失败: {ex.Message}");
            }
        }

        #region 文档上传功能

        // 存储已上传的文档信息
        private readonly List<UploadedDocument> _uploadedDocuments = new List<UploadedDocument>();

        /// <summary>
        /// 上传文档按钮点击事件
        /// </summary>
        private async void btnUploadDocument_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var openFileDialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择简历文件",
                    Filter = "Word文档 (*.docx;*.doc)|*.docx;*.doc|PDF文件 (*.pdf)|*.pdf|所有支持的格式 (*.docx;*.doc;*.pdf)|*.docx;*.doc;*.pdf",
                    Multiselect = false
                };

                if (openFileDialog.ShowDialog() == true)
                {
                    await ProcessUploadedFiles(openFileDialog.FileNames);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "文档上传失败");
                MessageBox.Show($"文档上传失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 处理上传的文件
        /// </summary>
        private async Task ProcessUploadedFiles(string[] filePaths)
        {
            ShowUploadStatus("正在处理上传文件...", true);

            try
            {
                foreach (var filePath in filePaths.Take(1))
                {
                    var fileInfo = new FileInfo(filePath);
                    
                    // 验证文件大小（限制为10MB）
                    if (fileInfo.Length > 10 * 1024 * 1024)
                    {
                        AppendLog($"文件 {fileInfo.Name} 超过10MB限制，已跳过");
                        continue;
                    }

                    // 读取文件内容
                    string content = await ExtractDocumentContent(filePath);
                    
                    if (!string.IsNullOrEmpty(content))
                    {
                        // 创建上传文档对象
                        var uploadedDoc = new UploadedDocument
                        {
                            FileName = fileInfo.Name,
                            FilePath = filePath,
                            FileSize = fileInfo.Length,
                            ContentType = GetContentType(fileInfo.Extension),
                            Content = content,
                            UploadTime = DateTime.Now
                        };

                        if (_resumeProfileAIService == null)
                            throw new InvalidOperationException("AI简历画像服务尚未初始化");

                        ShowUploadStatus("AI正在生成岗位匹配画像...", true);
                        var profile = await _resumeProfileAIService.GenerateResumeProfileAsync(content);
                        txtResumeProfile.Text = profile;
                        _resumeProfileSourceName = fileInfo.Name;
                        lblResumeProfileInfo.Text = $"来源：{fileInfo.Name}（{DateTime.Now:yyyy-MM-dd HH:mm}）· 请核对内容后保存";

                        _uploadedDocuments.Clear();
                        _uploadedDocuments.Add(uploadedDoc);
                        AppendLog($"已从 {fileInfo.Name} 提取简历并生成画像，请检查后点击“保存当前画像”。");
                    }
                }

                UpdateUploadedDocumentsList();
                ShowUploadStatus("画像已生成；核对后点击保存，保存前岗位筛选仍使用旧画像。", false);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "处理上传文件时发生错误");
                ShowUploadStatus("上传失败", false);
                MessageBox.Show($"处理文件时发生错误: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void btnSaveResumeProfile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_resumeProfileAIService == null)
                    throw new InvalidOperationException("AI简历画像服务尚未初始化");
                if (string.IsNullOrWhiteSpace(txtResumeProfile.Text))
                {
                    lblResumeProfileSaveStatus.Text = "画像为空，请先上传简历并生成画像。";
                    return;
                }

                btnSaveResumeProfile.IsEnabled = false;
                lblResumeProfileSaveStatus.Text = "正在保存画像…";
                // 数据库提交完成后再显示成功，提示保留在保存按钮下方。
                await _resumeProfileAIService.SaveCurrentResumeProfileAsync(txtResumeProfile.Text);
                _resumeProfileSavedAt = DateTime.Now;
                var source = string.IsNullOrWhiteSpace(_resumeProfileSourceName) ? "手动编辑" : _resumeProfileSourceName;
                lblResumeProfileInfo.Text = $"当前画像已保存 · 来源：{source} · 更新时间：{_resumeProfileSavedAt:yyyy-MM-dd HH:mm:ss}";
                AppendLog("岗位匹配画像已保存；后续岗位筛选将使用此版本。");
                lblResumeProfileSaveStatus.Text = "保存成功，后续岗位匹配将使用这份画像。";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "保存岗位匹配画像失败");
                lblResumeProfileSaveStatus.Text = $"保存画像失败：{ex.Message}";
            }
            finally
            {
                btnSaveResumeProfile.IsEnabled = true;
            }
        }

        /// <summary>
        /// 从文档中提取文本内容
        /// </summary>
        private async Task<string> ExtractDocumentContent(string filePath)
        {
            try
            {
                // 使用DocumentReader工具类提取文档内容
                return await DocumentReader.ExtractTextAsync(filePath);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "提取文档内容失败: {FilePath}", filePath);
                throw;
            }
        }

        /// <summary>
        /// 将文档内容发送给AI服务
        /// </summary>
        private async Task SendDocumentToAI(UploadedDocument document)
        {
            try
            {
                if (_aiChatHelper != null)
                {
                    var message = $"""
                        我上传了一个文档，请帮我分析：

                        文档名称: {document.FileName}
                        文档类型: {document.ContentType}
                        文件大小: {document.FileSize} 字节
                        上传时间: {document.UploadTime:yyyy-MM-dd HH:mm:ss}

                        文档内容:
                        {document.Content}

                        请根据这个文档内容为我提供相关建议。
                        """;

                    // 发送给AI
                    await _aiChatHelper.SendChatMessageAsync(message);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "发送文档内容到AI失败");
                throw;
            }
        }

        /// <summary>
        /// 获取文件内容类型
        /// </summary>
        private string GetContentType(string extension)
        {
            return extension.ToLowerInvariant() switch
            {
                ".pdf" => "PDF文档",
                ".docx" => "Word文档",
                ".doc" => "Word文档",
                _ => "未知格式"
            };
        }

        /// <summary>
        /// 显示上传状态
        /// </summary>
        private void ShowUploadStatus(string message, bool showProgress)
        {
            var statusBorder = FindName("uploadStatusBorder") as Border;
            var statusText = FindName("lblUploadStatus") as TextBlock;
            var progressBar = FindName("uploadProgress") as ProgressBar;

            if (statusBorder != null && statusText != null)
            {
                statusBorder.Visibility = Visibility.Visible;
                statusText.Text = message;
                
                if (progressBar != null)
                {
                    progressBar.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
                }

                // 如果不显示进度条，3秒后隐藏状态
                if (!showProgress)
                {
                    var timer = new System.Windows.Threading.DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(3)
                    };
                    timer.Tick += (s, e) =>
                    {
                        statusBorder.Visibility = Visibility.Collapsed;
                        timer.Stop();
                    };
                    timer.Start();
                }
            }
        }

        /// <summary>
        /// 更新已上传文档列表显示
        /// </summary>
        private void UpdateUploadedDocumentsList()
        {
            var docsBorder = FindName("uploadedDocsBorder") as Border;
            var docsList = FindName("uploadedDocsList") as ItemsControl;

            if (docsBorder != null && docsList != null)
            {
                if (_uploadedDocuments.Count > 0)
                {
                    docsBorder.Visibility = Visibility.Visible;
                    docsList.ItemsSource = _uploadedDocuments;
                }
                else
                {
                    docsBorder.Visibility = Visibility.Collapsed;
                    docsList.ItemsSource = null;
                }
            }
        }

        /// <summary>
        /// 移除已上传的文档
        /// </summary>
        private void RemoveUploadedDoc_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is Button button && button.Tag is UploadedDocument doc)
                {
                    _uploadedDocuments.Remove(doc);
                    UpdateUploadedDocumentsList();
                    AppendLog($"已移除文档: {doc.FileName}");
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "移除文档失败");
            }
        }

        #endregion

        protected override void OnClosed(EventArgs e)
        {
            try
            {
                _cancellationTokenSource?.Cancel();
                _platformManager?.StopAll();
                _httpClient?.Dispose();
                _loggerFactory?.Dispose();
                _configManager?.Dispose();
                _dataManager?.Dispose();
                _resumeProfileAIService?.Dispose();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "清理资源时发生异常");
            }
            finally
            {
                base.OnClosed(e);
            }
        }

        private async void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_dataManager == null) return;

                // Only handle when the TabControl itself raised the event — ignore bubbled events from child controls (e.g. DataGrid.SelectionChanged)
                if (sender is not System.Windows.Controls.TabControl tabControl) return;
                if (!object.ReferenceEquals(e.OriginalSource, tabControl) && !object.ReferenceEquals(e.Source, tabControl))
                {
                    // This event came from a child control (like DataGrid.SelectionChanged). Ignore it.
                    return;
                }

                // Find the selected TabItem
                if (tabControl.SelectedItem is System.Windows.Controls.TabItem selectedTab)
                {
                    // Compare by name if available
                    if (selectedTab.Name == "tabDataManagement" || (selectedTab.Header as string)?.Contains("数据管理") == true)
                    {
                        AppendLog("切换到数据管理页，正在加载统计与详情...");
                        await LoadPlatformDetailsAsync();
                        await Dispatcher.InvokeAsync(() => btnRefreshStats_Click(this, new RoutedEventArgs()));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "切换选项卡时加载统计失败");
            }
        }

        private string GetSelectedPlatformNameFromComboBox()
        {
            try
            {
                var combo = FindName("cmbPlatformSelect") as System.Windows.Controls.ComboBox;
                if (combo?.SelectedItem is System.Windows.Controls.ComboBoxItem item)
                {
                    return item.Content?.ToString() ?? "Boss直聘";
                }

                return "Boss直聘";
            }
            catch
            {
                return "Boss直聘";
            }
        }

        private async void CmbPlatformSelect_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            await LoadPlatformDetailsAsync();
        }

        private async Task LoadPlatformDetailsAsync()
        {
            try
            {
                if (_dataManager == null) return;

                var platformName = GetSelectedPlatformNameFromComboBox();
                AppendLog($"加载平台数据详情: {platformName}");

              
                // Load full platform data
                var platformData = await _dataManager.LoadPlatformDataAsync(platformName);

                // Bind to DataGrids
                Dispatcher.Invoke(() =>
                {
                    if (FindName("dgAppliedJobs") is System.Windows.Controls.DataGrid dgA)
                    {
                        dgA.ItemsSource = platformData.AppliedJobs;
                    }

                    if (FindName("dgViewedJobs") is System.Windows.Controls.DataGrid dgV)
                    {
                        dgV.ItemsSource = platformData.ViewedJobs;
                    }
                });

                AppendLog("平台数据加载完成");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "加载平台详情失败");
                AppendLog($"加载平台详情失败: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 简单的服务提供者实现
    /// </summary>
    public class SimpleServiceProvider : IServiceProvider
    {
        private readonly HttpClient _httpClient;
        private readonly ILoggerFactory _loggerFactory;
        private readonly CSharpAIService _aiService;
        private readonly AppConfig _appConfig;
        private readonly DataManager? _dataManager;
        private readonly RetryService _retryService;
        private readonly ExceptionHandler _exceptionHandler;
        private readonly Action<string>? _uiLogAction;

        public SimpleServiceProvider(
            HttpClient httpClient,
            ILoggerFactory loggerFactory,
            CSharpAIService aiService,
            AppConfig appConfig,
            DataManager? dataManager,
            Action<string>? uiLogAction = null)
        {
            _httpClient = httpClient;
            _loggerFactory = loggerFactory;
            _aiService = aiService;
            _appConfig = appConfig;
            _dataManager = dataManager;
            _uiLogAction = uiLogAction;

            // 创建异常处理器和重试服务
            _exceptionHandler = new ExceptionHandler(_loggerFactory.CreateLogger<ExceptionHandler>());
            _retryService = new RetryService(_loggerFactory.CreateLogger<RetryService>(), _exceptionHandler);
        }

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(BossService))
            {
                var logger = _loggerFactory.CreateLogger<BossService>();
                var service = new BossService(_httpClient, logger, _aiService, _appConfig, _dataManager, _uiLogAction);
                // 通过反射设置 RetryService（因为基类构造函数限制）
                SetRetryService(service);
                return service;
            }

            if (serviceType == typeof(ZhilianService))
            {
                var logger = _loggerFactory.CreateLogger<ZhilianService>();
                var service = new ZhilianService(_httpClient, logger, _aiService, _appConfig, _dataManager, _uiLogAction);
                SetRetryService(service);
                return service;
            }

            if (serviceType == typeof(Job51Service))
            {
                var logger = _loggerFactory.CreateLogger<Job51Service>();
                var service = new Job51Service(_httpClient, logger, _aiService, _appConfig, _uiLogAction, _dataManager);
                SetRetryService(service);
                return service;
            }

            if (serviceType == typeof(RetryService))
            {
                return _retryService;
            }

            if (serviceType == typeof(ExceptionHandler))
            {
                return _exceptionHandler;
            }

            return null;
        }

        private void SetRetryService(object service)
        {
            // 通过反射设置 RetryService
            var field = service.GetType().BaseType?.GetField("_retryService",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(service, _retryService);
        }
    }
}
