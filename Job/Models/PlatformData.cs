using System.Collections.Generic;

namespace JobsManage.Models;

/// <summary>
/// 通用平台数据模型
/// 用于存储各平台的黑名单和已投递职位信息
/// </summary>
public class PlatformData
{
    /// <summary>
    /// 黑名单公司列表
    /// </summary>
    public List<string> BlackCompanies { get; set; } = new();

    /// <summary>
    /// 黑名单HR列表
    /// </summary>
    public List<string> BlackRecruiters { get; set; } = new();

    /// <summary>
    /// 黑名单职位列表
    /// </summary>
    public List<string> BlackJobs { get; set; } = new();

    /// <summary>
    /// 已投递职位列表（完整职位信息）
    /// </summary>
    public List<AppliedJobEntry> AppliedJobs { get; set; } = new();

    /// <summary>
    /// 已浏览不合适职位列表
    /// </summary>
    public List<ViewedJobEntry> ViewedJobs { get; set; } = new();

    /// <summary>
    /// 数据版本号，用于数据迁移
    /// </summary>
    public string Version { get; set; } = "2.0";

    /// <summary>
    /// 最后更新时间
    /// </summary>
    public DateTime LastUpdated { get; set; } = DateTime.Now;
}