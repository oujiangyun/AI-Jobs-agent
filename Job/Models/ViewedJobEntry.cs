namespace JobsManage.Models;

/// <summary>
/// 已浏览不合适职位记录
/// </summary>
public class ViewedJobEntry
{
    /// <summary>
    /// 记录 ID
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// 平台 ID
    /// </summary>
    public long PlatformId { get; set; }

    /// <summary>
    /// 公司名称
    /// </summary>
    public string CompanyName { get; set; } = string.Empty;

    /// <summary>
    /// 职位名称
    /// </summary>
    public string JobName { get; set; } = string.Empty;

    /// <summary>
    /// 职位 URL
    /// </summary>
    public string JobUrl { get; set; } = string.Empty;

    /// <summary>
    /// 不合适原因
    /// </summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>
    /// 浏览时间
    /// </summary>
    public DateTime ViewedAt { get; set; }
}
