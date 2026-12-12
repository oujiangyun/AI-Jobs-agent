using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JobsManage.Data;
using JobsManage.Models;
using JobsManage.Services;

namespace JobsManage.Extensions;

/// <summary>
/// 服务集合扩展方法
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 添加数据库服务
    /// </summary>
    /// <param name="services">服务集合</param>
    /// <param name="configuration">配置</param>
    /// <returns>服务集合</returns>
    public static IServiceCollection AddDatabaseServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // 注册数据库配置
        var databaseConfig = configuration.GetSection("Database").Get<DatabaseConfig>() ?? new DatabaseConfig();
        services.AddSingleton(databaseConfig);

        // 从连接字符串中提取数据库路径
        var connectionString = databaseConfig.ConnectionString;
        var databasePath = ExtractDatabasePath(connectionString);

        // 注册 DatabaseContext
        services.AddSingleton<DatabaseContext>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<DatabaseContext>>();
            return new DatabaseContext(databasePath, logger);
        });

        // 注册 SQLiteRepository
        services.AddSingleton<SQLiteRepository>(sp =>
        {
            var context = sp.GetRequiredService<DatabaseContext>();
            var logger = sp.GetRequiredService<ILogger<SQLiteRepository>>();
            return new SQLiteRepository(context, logger);
        });

        // 注册重构后的 DataManager
        services.AddSingleton<JobsManage.Services.DataManager>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<JobsManage.Services.DataManager>>();
            var repository = sp.GetRequiredService<SQLiteRepository>();
            var dataDirectory = "Data";
            return new JobsManage.Services.DataManager(logger, repository, dataDirectory);
        });

        return services;
    }

    /// <summary>
    /// 初始化数据库
    /// </summary>
    /// <param name="serviceProvider">服务提供者</param>
    /// <returns>异步任务</returns>
    public static async Task InitializeDatabaseAsync(this IServiceProvider serviceProvider)
    {
        var logger = serviceProvider.GetRequiredService<ILogger<DatabaseContext>>();

        try
        {
            // 数据库已在 DatabaseContext 构造函数中初始化
            logger.LogInformation("数据库初始化完成");
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "数据库初始化失败");
            throw;
        }
    }

    /// <summary>
    /// 从连接字符串中提取数据库路径
    /// </summary>
    private static string ExtractDatabasePath(string connectionString)
    {
        // 解析 "Data Source=Data/jobs.db" 格式
        var parts = connectionString.Split(';');
        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring("Data Source=".Length).Trim();
            }
        }

        // 默认路径
        return "Data/jobs.db";
    }
}
