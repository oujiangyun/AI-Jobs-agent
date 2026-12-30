using System.Collections.Concurrent;
using System.Text.Json;

namespace JobsManage.Discovery;

/// <summary>
/// Greenhouse 公开 board。端点 <c>/v1/boards/{token}/jobs?content=true</c> 免 key、返回 JD 全文，
/// 是目前覆盖中大型科技公司与外企中国分部性价比最高的发现来源。
/// {token} 从 <c>boards.greenhouse.io/{token}</c> 直接反推。
/// </summary>
public sealed class GreenhouseBoardClient : IJobBoardClient
{
    private const string ApiRoot = "https://boards-api.greenhouse.io/v1/boards";
    private static readonly ConcurrentDictionary<string, string> CompanyNames = new(StringComparer.OrdinalIgnoreCase);

    public string SourceName => "greenhouse";

    public string ExampleBoardToken => "gitlab";

    public async Task<JobBoardSnapshot> FetchAsync(string boardToken, CancellationToken cancellationToken = default)
    {
        var token = (boardToken ?? "").Trim();
        if (token.Length == 0)
            throw new JobBoardFetchException("INVALID_ARGUMENT", "greenhouse 需要 board 标识（例如 gitlab）。");
        if (!token.All(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.'))
            throw new JobBoardFetchException("INVALID_ARGUMENT", "board 标识只能包含字母、数字、减号、下划线和点。");

        var sourceId = $"greenhouse:{token}";
        var fetchedAt = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        var body = await JobBoardHttp.GetStringAsync($"{ApiRoot}/{token}/jobs?content=true", SourceName, cancellationToken)
            .ConfigureAwait(false);

        var company = await ResolveCompanyNameAsync(token, cancellationToken).ConfigureAwait(false);
        if (company == null)
        {
            company = token;
            warnings.Add("未能读取 board 名称，公司名暂用 board 标识。");
        }

        using var document = JobBoardHttp.ParseJson(body, SourceName);
        if (!document.RootElement.TryGetProperty("jobs", out var jobs) || jobs.ValueKind != JsonValueKind.Array)
            throw new JobBoardFetchException("INVALID_RESPONSE", "Greenhouse 响应缺少 jobs 数组。");

        var leads = new List<JobLead>(jobs.GetArrayLength());
        foreach (var job in jobs.EnumerateArray())
        {
            var id = JobBoardHttp.ReadInt64(job, "id");
            var title = JobLeadText.Normalize(JobBoardHttp.ReadString(job, "title"));
            var url = JobBoardHttp.ReadString(job, "absolute_url");
            if (id == null || title.Length == 0 || url.Length == 0) continue;

            var location = JobLeadText.Normalize(JobBoardHttp.ReadObject(job, "location") is { } loc
                ? JobBoardHttp.ReadString(loc, "name")
                : "");
            var description = JobLeadText.ToPlainText(JobBoardHttp.ReadString(job, "content"));
            var postedAt = JobLeadText.ParseTimestamp(JobBoardHttp.ReadString(job, "updated_at"));

            leads.Add(new JobLead
            {
                SourceId = sourceId,
                SourceKind = "ats",
                BoardToken = token,
                ExternalId = id.Value.ToString(),
                Company = company,
                Title = title,
                Location = location,
                Remote = JobLeadText.DetectRemote(location),
                PostedAt = postedAt,
                TimestampKind = "updated",
                Url = url,
                DescriptionText = description,
                Fingerprint = JobLeadText.Fingerprint(company, title, location),
                ContentHash = JobLeadText.ContentHash(description)
            });
        }

        warnings.Add("Greenhouse 不提供原始发布时间，postedAt 实际是 updated_at（最近更新时间），timestampKind=updated。");

        return new JobBoardSnapshot(SourceName, token, sourceId, fetchedAt, leads, warnings);
    }

    private static async Task<string?> ResolveCompanyNameAsync(string token, CancellationToken cancellationToken)
    {
        if (CompanyNames.TryGetValue(token, out var cached)) return cached;
        try
        {
            var body = await JobBoardHttp.GetStringAsync($"{ApiRoot}/{token}", "greenhouse", cancellationToken)
                .ConfigureAwait(false);
            using var document = JobBoardHttp.ParseJson(body, "greenhouse");
            var name = JobLeadText.Normalize(JobBoardHttp.ReadString(document.RootElement, "name"));
            if (name.Length == 0) return null;
            CompanyNames[token] = name;
            return name;
        }
        catch (JobBoardFetchException)
        {
            return null;
        }
    }
}
