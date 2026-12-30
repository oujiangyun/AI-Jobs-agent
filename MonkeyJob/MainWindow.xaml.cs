using System.Text.Json;
using JobsManage.AI;
using JobsManage.Models;
using JobsManage.Services;
using JobsManage.Utils;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using MonkeyJob.ViewModels;
using MonkeyJob.Control;

namespace MonkeyJob
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const string AiModelSettingKey = "AI.ModelConnection";
        private sealed record AiModelConnection(string? BaseUrl, string? ApiKey, string? Model);
        private const string Job51AttachmentSettingKey = "Job51.PreferredAttachmentName";
        private AppConfig? _appConfig;
        private IJobPlatformManager? _platformManager;
        private ConfigManager? _configManager;
        private DataManager? _dataManager;
        private readonly HttpClient _httpClient;
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<MainWindow> _logger;
        private CancellationTokenSource? _cancellationTokenSource;
        private DateTime _executionStartTime;

        private readonly MainViewModel _viewModel;
        // UI控件引用（通过FindName动态获取）
        private System.Windows.Controls.TextBlock? _lblBossStats;
        private System.Windows.Controls.TextBlock? _lblZhilianStats;
        private System.Windows.Controls.TextBlock? _lblJob51Stats;
        private System.Windows.Controls.TextBox? _txtDataDetails;

        public MainWindow(JobsManage.Services.DataManager dataManager)
        {
            InitializeComponent();

            _viewModel = new MainViewModel();
            DataContext = _viewModel;
            InitializeWorkbenchPlatforms();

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

            _controlServer = new LocalControlServer(HandleCliRequestAsync, message =>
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
            var configInitialization = Task.Run(async () =>
            {
                await LoadConfigAsync();
                await SyncConfirmedCliHistoryOnStartupAsync();
                Dispatcher.Invoke(() =>
                {
                    UpdateUIFromConfig();
                    CheckLoginStatusOnStartup();
                    AppendLog("智能投递系统启动完成");
                });
            });

            // 画像功能独立初始化，等待配置完成后再读取已保存的画像。
            Loaded += async (_, _) =>
            {
                try
                {
                    await configInitialization;
                    if (_resumeProfileAIService != null || _appConfig == null)
                        return;

                    if (!InitializeResumeProfileService(_appConfig.AI)) return;
                    await LoadSavedProfileAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "简历画像初始化失败");
                    AppendLog($"简历画像初始化失败: {ex.Message}");
                }
            };
        }

        private bool InitializeResumeProfileService(AIConfig ai)
        {
            var previous = _resumeProfileAIService;
            _resumeProfileAIService = null;
            try
            {
                if (string.IsNullOrWhiteSpace(ai.ApiKey))
                {
                    AppendLog("请在设置中填写 API 密钥并保存配置，以启用画像匹配。");
                    return false;
                }
                if (string.IsNullOrWhiteSpace(ai.Model) || !Uri.TryCreate(ai.BaseUrl, UriKind.Absolute, out var endpoint)
                    || endpoint.Scheme is not ("http" or "https"))
                {
                    AppendLog("请检查 API 地址和模型名称，再保存配置。");
                    return false;
                }
                _resumeProfileAIService = new CSharpAIService("简历画像", ai);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("简历画像服务初始化失败：{Type}", ex.GetType().Name);
                AppendLog($"简历画像服务初始化失败（{ex.GetType().Name}），请检查模型配置。");
                return false;
            }
            finally
            {
                previous?.Dispose();
            }
        }

        private async Task LoadSavedProfileAsync()
        {
            var service = _resumeProfileAIService;
            if (service == null || !string.IsNullOrWhiteSpace(txtResumeProfile.Text)) return;
            var savedProfile = await service.GetCurrentResumeProfileAsync();
            if (service != _resumeProfileAIService || !string.IsNullOrWhiteSpace(txtResumeProfile.Text)
                || string.IsNullOrWhiteSpace(savedProfile)) return;
            txtResumeProfile.Text = savedProfile;
            lblResumeProfileInfo.Text = "已加载数据库中的当前画像；修改后点击保存即可更新。";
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
                _appConfig.Job51 ??= new Job51Config();
                var legacyAttachmentName = _appConfig.Job51.PreferredAttachmentName;
                // 自主投递只使用从数据库加载或成功写入的偏好。
                _appConfig.Job51.PreferredAttachmentName = "";
                try
                {
                    var repository = _dataManager?.GetRepository() ?? throw new InvalidOperationException("数据库未初始化");
                    var name = await repository.GetSettingAsync(Job51AttachmentSettingKey);
                    if (name is null)
                    {
                        var legacyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "AIJobsAgent", "job51-default-attachment.txt");
                        var legacyValue = File.Exists(legacyPath) ? await File.ReadAllTextAsync(legacyPath) : legacyAttachmentName;
                        await repository.SaveSettingAsync(Job51AttachmentSettingKey, legacyValue?.Trim() ?? "", overwrite: false);
                        name = await repository.GetSettingAsync(Job51AttachmentSettingKey);
                    }
                    _appConfig.Job51.PreferredAttachmentName = name ?? "";
                }
                catch (Exception ex)
                {
                    var message = $"读取 51job 默认附件失败：{ex.Message}";
                    await Dispatcher.InvokeAsync(() => job51AttachmentSaveStatus.Text = message);
                    AppendLog(message);
                }

                await LoadAiModelConnectionAsync();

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

        private async Task LoadAiModelConnectionAsync()
        {
            var ai = _appConfig!.AI ??= new AIConfig();
            try
            {
                var repository = _dataManager?.GetRepository() ?? throw new InvalidOperationException("数据库未初始化");
                var value = await repository.GetSettingAsync(AiModelSettingKey);
                if (value is null)
                {
                    // 首次升级仅迁移旧地址和模型。旧密钥需要在服务商后台撤销。
                    var initial = new AiModelConnection(ai.BaseUrl, null, ai.Model);
                    await repository.SaveSettingAsync(AiModelSettingKey, JsonSerializer.Serialize(initial), overwrite: false);
                    value = await repository.GetSettingAsync(AiModelSettingKey);
                }

                var connection = JsonSerializer.Deserialize<AiModelConnection>(value ?? "null")
                    ?? throw new InvalidOperationException("模型配置记录为空");
                ai.BaseUrl = connection.BaseUrl;
                ai.ApiKey = connection.ApiKey;
                ai.Model = connection.Model;
            }
            catch (Exception ex)
            {
                ai.ApiKey = null;
                _logger.LogWarning("读取数据库模型配置失败（{ErrorType}）", ex.GetType().Name);
                AppendLog("读取数据库模型配置失败，请检查数据库后重试。");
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

        private async void btnSaveConfig_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UpdateConfigFromUI();

                if (_configManager != null && _appConfig != null)
                {
                    var attachmentName = _viewModel.Job51PreferredAttachmentName.Trim();
                    try
                    {
                        // 先独立保存附件，其他配置的校验失败时也能保留本次输入。
                        var repository = _dataManager?.GetRepository() ?? throw new InvalidOperationException("数据库未初始化");
                        await repository.SaveSettingAsync(Job51AttachmentSettingKey, attachmentName);
                        _appConfig.Job51.PreferredAttachmentName = attachmentName;
                        job51AttachmentSaveStatus.Text = attachmentName.Length == 0
                            ? "默认附件已清空。" : $"已保存默认附件「{attachmentName}」。";
                    }
                    catch (Exception ex)
                    {
                        job51AttachmentSaveStatus.Text = $"保存 51job 默认附件失败：{ex.Message}";
                        AppendLog(job51AttachmentSaveStatus.Text);
                    }

                    // 一条记录保存三个字段，避免只写入其中一部分。
                    var settingsRepository = _dataManager?.GetRepository() ?? throw new InvalidOperationException("数据库未初始化");
                    var ai = _appConfig.AI;
                    var modelConnection = new AiModelConnection(ai.BaseUrl, ai.ApiKey, ai.Model);
                    await settingsRepository.SaveSettingAsync(AiModelSettingKey, JsonSerializer.Serialize(modelConnection));
                    if (InitializeResumeProfileService(ai))
                    {
                        AppendLog("已更新 AI 服务，可使用画像匹配。");
                        await LoadSavedProfileAsync();
                    }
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

                workbenchLog?.ScrollToEnd();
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

       

       

        protected override void OnClosed(EventArgs e)
        {
            _chromeBridge.Dispose();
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
                    return item.Content?.ToString() ?? "智联招聘";
                }

                return "智联招聘";
            }
            catch
            {
                return "智联招聘";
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
}
