namespace JobsManage.Exceptions;

/// <summary>
/// 数据库操作异常
/// </summary>
public class DatabaseException : Exception
{
    /// <summary>
    /// 创建数据库异常实例
    /// </summary>
    public DatabaseException()
    {
    }

    /// <summary>
    /// 创建带消息的数据库异常实例
    /// </summary>
    /// <param name="message">异常消息</param>
    public DatabaseException(string message) : base(message)
    {
    }

    /// <summary>
    /// 创建带消息和内部异常的数据库异常实例
    /// </summary>
    /// <param name="message">异常消息</param>
    /// <param name="innerException">内部异常</param>
    public DatabaseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
