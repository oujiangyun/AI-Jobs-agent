using System.Configuration;
using System.Data;
using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JobsManage.Extensions;
using JobsManage.Utils;

namespace MonkeyJob
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private IServiceProvider? _serviceProvider;
        private IConfiguration? _configuration;

        protected override async void OnStartup(StartupEventArgs e)
        {
            // Visual Studio inherits NODE_OPTIONS from Windows. Prepare it before any driver is started.
            PlaywrightDriverEnvironment.Configure();
            base.OnStartup(e);

            try
            {
                // 构建配置
                _configuration = BuildConfiguration();

                // 配置服务
                var services = new ServiceCollection();
                ConfigureServices(services);

                // 构建服务提供者
                _serviceProvider = services.BuildServiceProvider();

                // 初始化数据库
                await _serviceProvider.InitializeDatabaseAsync();

                // 启动主窗口
                var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
                mainWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"应用启动失败: {ex.Message}\n\n{ex.StackTrace}",
                    "启动错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown();
            }
        }

        private IConfiguration BuildConfiguration()
        {
            var builder = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);

            return builder.Build();
        }

        private void ConfigureServices(IServiceCollection services)
        {
            // 注册配置
            services.AddSingleton(_configuration!);

            // 配置日志
            services.AddLogging(builder =>
            {
                builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Information);
            });

            // 注册数据库服务
            services.AddDatabaseServices(_configuration!);

            // 注册主窗口（需要 DataManager 依赖）
            services.AddTransient<MainWindow>(sp =>
            {
                var dataManager = sp.GetRequiredService<JobsManage.Services.DataManager>();
                return new MainWindow(dataManager);
            });
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // 释放服务提供者
            if (_serviceProvider is IDisposable disposable)
            {
                disposable.Dispose();
            }

            base.OnExit(e);
        }
    }
}
