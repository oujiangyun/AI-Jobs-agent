namespace JobsManage.Models;

/// <summary>
/// 职位搜索结果
/// </summary>
public class JobSearchResult
{
    /// <summary>
    /// 平台名称
    /// </summary>
    public string Platform { get; set; } = string.Empty;

    /// <summary>
    /// 已投递的职位列表
    /// </summary>
    public List<Job> AppliedJobs { get; set; } = new();

    /// <summary>
    /// 投递总数
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Success { get; set; }

    public JobMatchStatus? StopReason { get; set; }

    /// <summary>
    /// 错误信息
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// 开始时间
    /// </summary>
    public DateTime StartTime { get; set; }

    /// <summary>
    /// 结束时间
    /// </summary>
    public DateTime EndTime { get; set; }

    /// <summary>
    /// 执行时长
    /// </summary>
    public TimeSpan Duration => EndTime - StartTime;
}