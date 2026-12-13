namespace JobsManage.Models;

/// <summary>
/// 投递结果
/// </summary>
public class ApplyResult
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Success { get; set; }

    public JobMatchResult? JobMatch { get; set; }

    // 点击已经发出时，缺少明确回执需要暂停本轮处理。
    public bool RequiresVerification { get; set; }

    /// <summary>
    /// 结果消息
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// 是否达到投递限制
    /// </summary>
    public bool IsLimitReached { get; set; }

    /// <summary>
    /// 投递时间
    /// </summary>
    public DateTime ApplyTime { get; set; } = DateTime.Now;

    /// <summary>
    /// 创建成功结果
    /// </summary>
    public static ApplyResult CreateSuccess(string message = "投递成功")
    {
        return new ApplyResult { Success = true, Message = message };
    }

    /// <summary>
    /// 创建失败结果
    /// </summary>
    public static ApplyResult CreateFailure(string message, bool isLimitReached = false)
    {
        return new ApplyResult 
        { 
            Success = false, 
            Message = message, 
            IsLimitReached = isLimitReached 
        };
    }
}
internal sealed class SubmissionUncertainException(string message) : Exception(message);
