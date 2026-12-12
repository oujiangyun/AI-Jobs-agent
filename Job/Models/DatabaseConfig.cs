namespace JobsManage.Models;

/// <summary>
/// 数据库配置
/// </summary>
public class DatabaseConfig
{
    /// <summary>
    /// 数据库提供程序（默认 SQLite）
    /// </summary>
    public string Provider { get; set; } = "SQLite";

    /// <summary>
    /// 数据库连接字符串
    /// </summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// 是否启用 WAL 模式
    /// </summary>
    public bool EnableWAL { get; set; } = true;

    /// <summary>
    /// 命令超时时间（秒）
    /// </summary>
    public int CommandTimeout { get; set; } = 30;

    /// <summary>
    /// 连接池大小
    /// </summary>
    public int PoolSize { get; set; } = 10;
}
