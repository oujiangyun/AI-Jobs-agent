namespace JobsManage.Models;

/// <summary>
/// 已投递职位记录
/// </summary>
public class AppliedJobEntry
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
    /// 薪资
    /// </summary>
    public string Salary { get; set; } = string.Empty;

    /// <summary>
    /// 地点
    /// </summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>
    /// HR 名称
    /// </summary>
    public string RecruiterName { get; set; } = string.Empty;

    /// <summary>
    /// 投递时间
    /// </summary>
    public DateTime AppliedAt { get; set; }
}
