using System.IO;

namespace JobsManage.Models;

/// <summary>
/// 平台执行汇总报告
/// </summary>
public class JobPlatformSummary
{
    /// <summary>
    /// 执行开始时间
    /// </summary>
    public DateTime StartTime { get; set; }

    /// <summary>
    /// 执行结束时间
    /// </summary>
    public DateTime EndTime { get; set; }

    /// <summary>
    /// 总执行时长
    /// </summary>
    public TimeSpan TotalDuration => EndTime - StartTime;

    /// <summary>
    /// 所有平台的执行结果
    /// </summary>
    public List<JobSearchResult> PlatformResults { get; set; } = new();

    /// <summary>
    /// 成功执行的平台数量
    /// </summary>
    public int SuccessfulPlatforms => PlatformResults.Count(r => r.Success);

    /// <summary>
    /// 失败的平台数量
    /// </summary>
    public int FailedPlatforms => PlatformResults.Count(r => !r.Success);

    /// <summary>
    /// 总投递职位数量
    /// </summary>
    public int TotalAppliedJobs => PlatformResults.Sum(r => r.TotalCount);

    /// <summary>
    /// 所有投递的职位列表
    /// </summary>
    public List<Job> AllAppliedJobs => PlatformResults.SelectMany(r => r.AppliedJobs).ToList();

    /// <summary>
    /// 按平台分组的统计信息
    /// </summary>
    public Dictionary<string, PlatformStatistics> PlatformStatistics =>
        PlatformResults.ToDictionary(
            r => r.Platform,
            r => new PlatformStatistics
            {
                Success = r.Success,
                JobCount = r.TotalCount,
                Duration = r.Duration,
                ErrorMessage = r.ErrorMessage
            }
        );

    /// <summary>
    /// 生成汇总报告文本
    /// </summary>
    public string GenerateReport()
    {
        var report = new System.Text.StringBuilder();

        report.AppendLine("=== 智能投递系统执行报告 ===");
        report.AppendLine($"执行时间: {StartTime:yyyy-MM-dd HH:mm:ss} - {EndTime:yyyy-MM-dd HH:mm:ss}");
        report.AppendLine($"总耗时: {TotalDuration.TotalMinutes:F1} 分钟");
        report.AppendLine();

        report.AppendLine("=== 平台执行统计 ===");
        report.AppendLine($"成功平台: {SuccessfulPlatforms}");
        report.AppendLine($"失败平台: {FailedPlatforms}");
        report.AppendLine($"总投递职位: {TotalAppliedJobs}");
        report.AppendLine();

        report.AppendLine("=== 各平台详细结果 ===");
        foreach (var result in PlatformResults)
        {
            report.AppendLine($"平台: {result.Platform}");
            report.AppendLine($"  状态: {(result.Success ? "✅ 成功" : "❌ 失败")}");
            report.AppendLine($"  投递数量: {result.TotalCount}");
            report.AppendLine($"  执行时长: {result.Duration.TotalMinutes:F1} 分钟");

            if (!result.Success && !string.IsNullOrEmpty(result.ErrorMessage))
            {
                report.AppendLine($"  错误信息: {result.ErrorMessage}");
            }

            report.AppendLine();
        }

        if (AllAppliedJobs.Count > 0)
        {
            report.AppendLine("=== 投递职位详情 ===");
            var jobsByPlatform = AllAppliedJobs.GroupBy(j => j.Recruiter);

            foreach (var platformGroup in jobsByPlatform)
            {
                report.AppendLine($"{platformGroup.Key}:");
                foreach (var job in platformGroup.Take(10)) // 限制显示数量
                {
                    report.AppendLine($"  - {job.CompanyName} | {job.JobName} | {job.Salary} | {job.JobArea}");
                }

                if (platformGroup.Count() > 10)
                {
                    report.AppendLine($"  ... 还有 {platformGroup.Count() - 10} 个职位");
                }

                report.AppendLine();
            }
        }

        report.AppendLine("=== 报告结束 ===");

        return report.ToString();
    }

    /// <summary>
    /// 保存报告到文件
    /// </summary>
    public async Task SaveReportAsync(string filePath)
    {
        var report = GenerateReport();
        await File.WriteAllTextAsync(filePath, report, System.Text.Encoding.UTF8);
    }
}

/// <summary>
/// 单个平台的统计信息
/// </summary>
public class PlatformStatistics
{
    public bool Success { get; set; }
    public int JobCount { get; set; }
    public TimeSpan Duration { get; set; }
    public string? ErrorMessage { get; set; }
}