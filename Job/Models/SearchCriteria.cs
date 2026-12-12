namespace JobsManage.Models;

/// <summary>
/// 搜索条件
/// </summary>
public class SearchCriteria
{
    /// <summary>
    /// 关键词列表
    /// </summary>
    public List<string> Keywords { get; set; } = new();

    /// <summary>
    /// 城市列表
    /// </summary>
    public List<string> Cities { get; set; } = new();

    /// <summary>
    /// 薪资范围
    /// </summary>
    public string? SalaryRange { get; set; }

    /// <summary>
    /// 工作经验要求
    /// </summary>
    public List<string> Experience { get; set; } = new();

    /// <summary>
    /// 学历要求
    /// </summary>
    public List<string> Degree { get; set; } = new();

    /// <summary>
    /// 公司规模
    /// </summary>
    public List<string> CompanyScale { get; set; } = new();

    /// <summary>
    /// 是否启用AI
    /// </summary>
    public bool EnableAI { get; set; }

    /// <summary>
    /// 默认打招呼语
    /// </summary>
    public string DefaultGreeting { get; set; } = string.Empty;

    /// <summary>
    /// 过滤关键词
    /// </summary>
    public List<string> FilterKeywords { get; set; } = new();


    /// <summary>
    /// 最大投递量
    /// </summary>
    public int MaxApplyCount { get; set; } = 30;
}