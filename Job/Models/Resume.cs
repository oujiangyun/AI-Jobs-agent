using System.ComponentModel.DataAnnotations;

namespace JobsManage.Models;

/// <summary>
/// 简历模型
/// </summary>
public class Resume
{
    /// <summary>
    /// 简历ID
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// 姓名
    /// </summary>
    [Required]
    [StringLength(100)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 邮箱
    /// </summary>
    [StringLength(255)]
    public string? Email { get; set; }

    /// <summary>
    /// 电话
    /// </summary>
    [StringLength(50)]
    public string? Phone { get; set; }

    /// <summary>
    /// 教育背景
    /// </summary>
    public string? Education { get; set; }

    /// <summary>
    /// 工作经历
    /// </summary>
    public string? WorkExperience { get; set; }

    /// <summary>
    /// 技能专长
    /// </summary>
    public string? Skills { get; set; }

    /// <summary>
    /// 项目经验
    /// </summary>
    public string? Projects { get; set; }

    /// <summary>
    /// 完整简历内容（用于生成Word文档）
    /// </summary>
    [Required]
    public string FullContent { get; set; } = string.Empty;

    /// <summary>
    /// 文件名（可选）
    /// </summary>
    [StringLength(255)]
    public string? FileName { get; set; }

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>
/// 简历查询参数
/// </summary>
public class ResumeQueryParameters
{
    /// <summary>
    /// 姓名筛选
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 邮箱筛选
    /// </summary>
    public string? Email { get; set; }

    /// <summary>
    /// 开始时间
    /// </summary>
    public DateTime? StartDate { get; set; }

    /// <summary>
    /// 结束时间
    /// </summary>
    public DateTime? EndDate { get; set; }

    /// <summary>
    /// 分页页码
    /// </summary>
    public int Page { get; set; } = 1;

    /// <summary>
    /// 每页数量
    /// </summary>
    public int PageSize { get; set; } = 20;
}

/// <summary>
/// 简历数据（用于LLM分析）
/// </summary>
public class ResumeData
{
    /// <summary>
    /// 简历ID
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// 姓名
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 邮箱
    /// </summary>
    public string? Email { get; set; }

    /// <summary>
    /// 电话
    /// </summary>
    public string? Phone { get; set; }

    /// <summary>
    /// 教育背景
    /// </summary>
    public string? Education { get; set; }

    /// <summary>
    /// 工作经历
    /// </summary>
    public string? WorkExperience { get; set; }

    /// <summary>
    /// 技能专长
    /// </summary>
    public string? Skills { get; set; }

    /// <summary>
    /// 项目经验
    /// </summary>
    public string? Projects { get; set; }

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// 转换为LLM友好的JSON格式
    /// </summary>
    /// <returns>JSON格式的简历数据</returns>
    public string ToJson()
    {
        return System.Text.Json.JsonSerializer.Serialize(this, new System.Text.Json.JsonSerializerOptions 
        { 
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    /// <summary>
    /// 转换为LLM友好的文本格式
    /// </summary>
    /// <returns>格式化的简历文本</returns>
    public string ToLLMText()
    {
        var text = $"【候选人信息】\n";
        text += $"姓名：{Name}\n";
        
        if (!string.IsNullOrEmpty(Email))
            text += $"邮箱：{Email}\n";
            
        if (!string.IsNullOrEmpty(Phone))
            text += $"电话：{Phone}\n";

        if (!string.IsNullOrEmpty(Education))
        {
            text += $"\n【教育背景】\n{Education}\n";
        }

        if (!string.IsNullOrEmpty(WorkExperience))
        {
            text += $"\n【工作经历】\n{WorkExperience}\n";
        }

        if (!string.IsNullOrEmpty(Skills))
        {
            text += $"\n【技能专长】\n{Skills}\n";
        }

        if (!string.IsNullOrEmpty(Projects))
        {
            text += $"\n【项目经验】\n{Projects}\n";
        }

        return text;
    }
}