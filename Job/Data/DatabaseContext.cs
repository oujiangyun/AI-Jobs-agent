using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using JobsManage.Exceptions;
using System.IO;

namespace JobsManage.Data;

/// <summary>
/// 数据库上下文，负责数据库连接和初始化
/// </summary>
public class DatabaseContext : IDisposable
{
    private readonly string _databasePath;
    private readonly ILogger<DatabaseContext> _logger;
    private bool _disposed;

    /// <summary>
    /// 创建数据库上下文实例
    /// </summary>
    /// <param name="databasePath">数据库文件路径</param>
    /// <param name="logger">日志记录器</param>
    public DatabaseContext(string databasePath, ILogger<DatabaseContext> logger)
    {
        _databasePath = databasePath ?? throw new ArgumentNullException(nameof(databasePath));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        try
        {
            // 确保数据库目录存在
            var directory = Path.GetDirectoryName(_databasePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                _logger.LogInformation("创建数据库目录: {Directory}", directory);
            }

            // 初始化数据库
            InitializeDatabase();
            _logger.LogInformation("数据库初始化完成: {DatabasePath}", _databasePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "数据库初始化失败: {DatabasePath}", _databasePath);
            throw new DatabaseException($"数据库初始化失败: {_databasePath}", ex);
        }
    }

    /// <summary>
    /// 创建数据库连接
    /// </summary>
    /// <returns>数据库连接</returns>
    public SqliteConnection CreateConnection()
    {
        try
        {
            var connection = new SqliteConnection($"Data Source={_databasePath}");
            connection.Open();

            // 启用 WAL 模式以提高并发性能
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL;";
            command.ExecuteNonQuery();

            // 设置其他性能优化参数
            command.CommandText = "PRAGMA synchronous=NORMAL;";
            command.ExecuteNonQuery();

            command.CommandText = "PRAGMA cache_size=-64000;"; // 64MB cache
            command.ExecuteNonQuery();

            command.CommandText = "PRAGMA temp_store=MEMORY;";
            command.ExecuteNonQuery();

            return connection;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建数据库连接失败");
            throw new DatabaseException("创建数据库连接失败", ex);
        }
    }

    /// <summary>
    /// 初始化数据库，创建表和索引
    /// </summary>
    private void InitializeDatabase()
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var transaction = connection.BeginTransaction();
        try
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;

            // 用户设置与现有数据库一起保存，升级旧库时自动创建。
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS AppSettings (
                    SettingKey TEXT PRIMARY KEY NOT NULL,
                    SettingValue TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();

            // 创建平台表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Platforms (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE,
                    CreatedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime'))
                );
            ";
            command.ExecuteNonQuery();

            // 创建黑名单公司表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS BlacklistCompanies (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PlatformId INTEGER NOT NULL,
                    CompanyName TEXT NOT NULL,
                    AddedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime')),
                    FOREIGN KEY (PlatformId) REFERENCES Platforms(Id),
                    UNIQUE(PlatformId, CompanyName)
                );
            ";
            command.ExecuteNonQuery();

            // 创建黑名单 HR 表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS BlacklistRecruiters (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PlatformId INTEGER NOT NULL,
                    RecruiterName TEXT NOT NULL,
                    AddedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime')),
                    FOREIGN KEY (PlatformId) REFERENCES Platforms(Id),
                    UNIQUE(PlatformId, RecruiterName)
                );
            ";
            command.ExecuteNonQuery();

            // 创建黑名单职位表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS BlacklistJobs (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PlatformId INTEGER NOT NULL,
                    JobUrl TEXT NOT NULL,
                    AddedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime')),
                    FOREIGN KEY (PlatformId) REFERENCES Platforms(Id),
                    UNIQUE(PlatformId, JobUrl)
                );
            ";
            command.ExecuteNonQuery();

            // 创建已投递职位表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS AppliedJobs (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PlatformId INTEGER NOT NULL,
                    CompanyName TEXT NOT NULL,
                    JobName TEXT NOT NULL,
                    JobUrl TEXT NOT NULL,
                    Salary TEXT,
                    Location TEXT,
                    RecruiterName TEXT,
                    AppliedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime')),
                    FOREIGN KEY (PlatformId) REFERENCES Platforms(Id),
                    UNIQUE(PlatformId, JobUrl)
                );
            ";
            command.ExecuteNonQuery();

            // 创建已浏览不合适职位表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS ViewedJobs (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PlatformId INTEGER NOT NULL,
                    CompanyName TEXT NOT NULL,
                    JobName TEXT NOT NULL,
                    JobUrl TEXT NOT NULL,
                    Reason TEXT,
                    ViewedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime')),
                    FOREIGN KEY (PlatformId) REFERENCES Platforms(Id),
                    UNIQUE(PlatformId, JobUrl)
                );
            ";
            command.ExecuteNonQuery();

            // 创建简历表
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Resumes (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Email TEXT,
                    Phone TEXT,
                    Education TEXT,
                    WorkExperience TEXT,
                    Skills TEXT,
                    Projects TEXT,
                    FullContent TEXT NOT NULL,
                    FileName TEXT,
                    CreatedAt TEXT NOT NULL DEFAULT (datetime('now', 'localtime'))
                );
            ";
            command.ExecuteNonQuery();

            // 创建聊天记录表，兼容已有数据库中的表结构
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS ChatMessage (
                    ID INTEGER PRIMARY KEY AUTOINCREMENT,
                    JSON TEXT
                );
            ";
            command.ExecuteNonQuery();

            // 创建索引以优化查询性能
            // 黑名单公司索引
            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_blacklist_companies_platform 
                ON BlacklistCompanies(PlatformId);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_blacklist_companies_name 
                ON BlacklistCompanies(CompanyName);
            ";
            command.ExecuteNonQuery();

            // 黑名单 HR 索引
            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_blacklist_recruiters_platform 
                ON BlacklistRecruiters(PlatformId);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_blacklist_recruiters_name 
                ON BlacklistRecruiters(RecruiterName);
            ";
            command.ExecuteNonQuery();

            // 黑名单职位索引
            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_blacklist_jobs_platform 
                ON BlacklistJobs(PlatformId);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_blacklist_jobs_url 
                ON BlacklistJobs(JobUrl);
            ";
            command.ExecuteNonQuery();

            // 已投递职位索引
            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_applied_jobs_platform 
                ON AppliedJobs(PlatformId);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_applied_jobs_url 
                ON AppliedJobs(JobUrl);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_applied_jobs_applied_at 
                ON AppliedJobs(AppliedAt);
            ";
            command.ExecuteNonQuery();

            // 已浏览职位索引
            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_viewed_jobs_platform 
                ON ViewedJobs(PlatformId);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_viewed_jobs_url 
                ON ViewedJobs(JobUrl);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_viewed_jobs_viewed_at 
                ON ViewedJobs(ViewedAt);
            ";
            command.ExecuteNonQuery();





            command.CommandText = @" CREATE TABLE IF NOT EXISTS SimpleResume (
	Content	TEXT
)";
            command.ExecuteNonQuery();






            // 简历表索引
            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_resumes_name 
                ON Resumes(Name);
            ";
            command.ExecuteNonQuery();

            command.CommandText = @"
                CREATE INDEX IF NOT EXISTS idx_resumes_created_at 
                ON Resumes(CreatedAt);
            ";
            command.ExecuteNonQuery();

          

         

            transaction.Commit();
            _logger.LogInformation("数据库表创建成功");
        }
        catch (Exception ex)
        {
            transaction.Rollback();
            _logger.LogError(ex, "创建数据库表失败");
            throw;
        }
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _logger.LogDebug("DatabaseContext 已释放");
    }
}
