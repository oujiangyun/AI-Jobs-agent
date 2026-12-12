using System.ComponentModel.DataAnnotations;
using System.Text;

namespace JobsManage.Models;

/// <summary>
/// 配置验证结果
/// </summary>
public class ValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();

    public void AddError(string error)
    {
        Errors.Add(error);
    }

    public void AddWarning(string warning)
    {
        Warnings.Add(warning);
    }

    public string GetSummary()
    {
        var summary = new StringBuilder();
        
        if (IsValid)
        {
            summary.AppendLine("✅ 配置验证通过");
        }
        else
        {
            summary.AppendLine("❌ 配置验证失败");
            summary.AppendLine("错误:");
            foreach (var error in Errors)
            {
                summary.AppendLine($"  - {error}");
            }
        }

        if (Warnings.Count > 0)
        {
            summary.AppendLine("警告:");
            foreach (var warning in Warnings)
            {
                summary.AppendLine($"  - {warning}");
            }
        }

        return summary.ToString();
    }
}

/// <summary>
/// 配置验证器
/// </summary>
public class ConfigValidator
{
    /// <summary>
    /// 验证完整的应用配置
    /// </summary>
    public ValidationResult ValidateConfig(AppConfig config)
    {
        var result = new ValidationResult();

        if (config == null)
        {
            result.AddError("配置对象不能为空");
            return result;
        }

        // 验证AI配置
        ValidateAIConfig(config.AI, result);

        // 验证Boss配置
        ValidateBossConfig(config.Boss, result);

        // 验证智联配置
        ValidateZhilianConfig(config.Zhilian, result);

        // 验证前程无忧配置
        ValidateJob51Config(config.Job51, result);

        // 验证过滤关键词
        ValidateFilterKeywords(config.FilterKeywords, result);

        return result;
    }

    /// <summary>
    /// 验证AI配置
    /// </summary>
    private void ValidateAIConfig(AIConfig aiConfig, ValidationResult result)
    {
        if (aiConfig == null)
        {
            result.AddWarning("AI配置为空，将无法使用AI功能");
            return;
        }

        if (string.IsNullOrEmpty(aiConfig.BaseUrl))
        {
            result.AddWarning("AI BaseUrl未配置，将无法使用AI功能");
        }
        else if (!Uri.TryCreate(aiConfig.BaseUrl, UriKind.Absolute, out _))
        {
            result.AddError("AI BaseUrl格式无效");
        }

        if (string.IsNullOrEmpty(aiConfig.ApiKey))
        {
            result.AddWarning("AI ApiKey未配置，将无法使用AI功能");
        }

        if (string.IsNullOrEmpty(aiConfig.Model))
        {
            result.AddWarning("AI Model未配置，将使用默认模型");
        }
    }

    /// <summary>
    /// 验证Boss配置
    /// </summary>
    private void ValidateBossConfig(BossConfig bossConfig, ValidationResult result)
    {
        if (bossConfig == null)
        {
            result.AddError("Boss配置不能为空");
            return;
        }

        if (bossConfig.Keywords == null || bossConfig.Keywords.Count == 0)
        {
            result.AddError("Boss关键词不能为空");
        }

        if (bossConfig.CityCode == null || bossConfig.CityCode.Count == 0)
        {
            result.AddError("Boss城市代码不能为空");
        }

        if (string.IsNullOrEmpty(bossConfig.Salary))
        {
            result.AddWarning("Boss薪资范围未配置");
        }

        if (string.IsNullOrEmpty(bossConfig.SayHi))
        {
            result.AddWarning("Boss打招呼语未配置，将使用默认内容");
        }

        if (bossConfig.WaitTime < 1 || bossConfig.WaitTime > 60)
        {
            result.AddWarning("Boss等待时间建议设置在1-60秒之间");
        }
    }

    /// <summary>
    /// 验证智联配置
    /// </summary>
    private void ValidateZhilianConfig(ZhilianConfig zhilianConfig, ValidationResult result)
    {
        if (zhilianConfig == null)
        {
            result.AddError("智联配置不能为空");
            return;
        }

        if (zhilianConfig.Keywords == null || zhilianConfig.Keywords.Count == 0)
        {
            result.AddError("智联关键词不能为空");
        }

        if (string.IsNullOrEmpty(zhilianConfig.CityCode))
        {
            result.AddError("智联城市代码不能为空");
        }

        if (string.IsNullOrEmpty(zhilianConfig.Salary))
        {
            result.AddWarning("智联薪资范围未配置");
        }
    }

    /// <summary>
    /// 验证前程无忧配置
    /// </summary>
    private void ValidateJob51Config(Job51Config job51Config, ValidationResult result)
    {
        if (job51Config == null)
        {
            result.AddError("前程无忧配置不能为空");
            return;
        }

        if (job51Config.Keywords == null || job51Config.Keywords.Count == 0)
        {
            result.AddError("前程无忧关键词不能为空");
        }

        if (string.IsNullOrEmpty(job51Config.JobArea))
        {
            result.AddError("前程无忧工作地区不能为空");
        }

        if (job51Config.Salary == null || job51Config.Salary.Count == 0)
        {
            result.AddWarning("前程无忧薪资范围未配置");
        }
    }

    /// <summary>
    /// 验证过滤关键词
    /// </summary>
    private void ValidateFilterKeywords(List<string> filterKeywords, ValidationResult result)
    {
        if (filterKeywords == null)
        {
            result.AddWarning("过滤关键词列表为空");
            return;
        }

        if (filterKeywords.Count > 50)
        {
            result.AddWarning("过滤关键词过多，可能影响性能");
        }

        var duplicates = filterKeywords.GroupBy(k => k.ToLower())
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicates.Count > 0)
        {
            result.AddWarning($"发现重复的过滤关键词: {string.Join(", ", duplicates)}");
        }
    }

    /// <summary>
    /// 验证平台是否启用
    /// </summary>
    public bool IsPlatformEnabled(AppConfig config, string platformName)
    {
        return platformName.ToLower() switch
        {
            "boss" => config.Boss?.Keywords?.Count > 0 && config.Boss?.CityCode?.Count > 0,
            "zhilian" => config.Zhilian?.Keywords?.Count > 0 && !string.IsNullOrEmpty(config.Zhilian?.CityCode),
            "job51" => config.Job51?.Keywords?.Count > 0 && !string.IsNullOrEmpty(config.Job51?.JobArea),
            _ => false
        };
    }

    /// <summary>
    /// 获取启用的平台列表
    /// </summary>
    public List<string> GetEnabledPlatforms(AppConfig config)
    {
        var enabledPlatforms = new List<string>();

        if (IsPlatformEnabled(config, "boss"))
            enabledPlatforms.Add("boss");

        if (IsPlatformEnabled(config, "zhilian"))
            enabledPlatforms.Add("zhilian");

        if (IsPlatformEnabled(config, "job51"))
            enabledPlatforms.Add("job51");

        return enabledPlatforms;
    }

    /// <summary>
    /// 验证单个平台配置
    /// </summary>
    public ValidationResult ValidatePlatformConfig(AppConfig config, string platformName)
    {
        var result = new ValidationResult();

        switch (platformName.ToLower())
        {
            case "boss":
                ValidateBossConfig(config.Boss, result);
                break;
            case "zhilian":
                ValidateZhilianConfig(config.Zhilian, result);
                break;
            case "job51":
                ValidateJob51Config(config.Job51, result);
                break;
            default:
                result.AddError($"未知的平台名称: {platformName}");
                break;
        }

        return result;
    }
}