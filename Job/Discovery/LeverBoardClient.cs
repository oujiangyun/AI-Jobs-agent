using System.Text.Json;

namespace JobsManage.Discovery;

/// <summary>
/// Lever 公开 board。端点 <c>/v0/postings/{token}?mode=json</c> 免 key，返回
/// <c>descriptionPlain</c> 与 <c>lists</c>，可直接拼成纯文本 JD。
/// {token} 从 <c>jobs.lever.co/{token}</c> 反推。
/// </summary>
public sealed class LeverBoardClient : IJobBoardClient
{
    private const string ApiRoot = "https://api.lever.co/v0/postings";

    public string SourceName => "lever";

    public string ExampleBoardToken => "leverdemo";

    public async Task<JobBoardSnapshot> FetchAsync(string boardToken, CancellationToken cancellationToken = default)
    {
        var token = (boardToken ?? "").Trim();
        if (token.Length == 0)
            throw new JobBoardFetchException("INVALID_ARGUMENT", "lever 需要 board 标识（例如 leverdemo）。");
        if (!token.All(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.'))
            throw new JobBoardFetchException("INVALID_ARGUMENT", "board 标识只能包含字母、数字、减号、下划线和点。");

        var sourceId = $"lever:{token}";
        var fetchedAt = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        var body = await JobBoardHttp.GetStringAsync($"{ApiRoot}/{token}?mode=json", SourceName, cancellationToken)
            .ConfigureAwait(false);

        using var document = JobBoardHttp.ParseJson(body, SourceName);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JobBoardFetchException("INVALID_RESPONSE", "Lever 响应不是岗位数组。");

        var leads = new List<JobLead>(document.RootElement.GetArrayLength());
        foreach (var posting in document.RootElement.EnumerateArray())
        {
            var id = JobBoardHttp.ReadString(posting, "id");
            var title = JobLeadText.Normalize(JobBoardHttp.ReadString(posting, "text"));
            var url = JobBoardHttp.ReadString(posting, "hostedUrl");
            if (id.Length == 0 || title.Length == 0 || url.Length == 0) continue;

            var categories = JobBoardHttp.ReadObject(posting, "categories");
            var location = JobLeadText.Normalize(categories is { } value
                ? JobBoardHttp.ReadString(value, "location")
                : "");

            var description = BuildDescription(posting);
            var postedAt = JobLeadText.FromUnixMilliseconds(JobBoardHttp.ReadInt64(posting, "createdAt"));

            leads.Add(new JobLead
            {
                SourceId = sourceId,
                SourceKind = "ats",
                BoardToken = token,
                ExternalId = id,
                Company = token,
                Title = title,
                Location = location,
                Remote = JobLeadText.DetectRemote(location),
                PostedAt = postedAt,
                TimestampKind = "created",
                Url = url,
                DescriptionText = description,
                Fingerprint = JobLeadText.Fingerprint(token, title, location),
                ContentHash = JobLeadText.ContentHash(description)
            });
        }

        if (leads.Count == 0) warnings.Add("该 board 当前没有公开岗位。");

        return new JobBoardSnapshot(SourceName, token, sourceId, fetchedAt, leads, warnings);
    }

    /// <summary>Lever 把正文拆成 descriptionPlain + lists[]，这里按原顺序拼回可读文本。</summary>
    private static string BuildDescription(JsonElement posting)
    {
        var parts = new List<string>();
        var plain = JobLeadText.ToPlainText(JobBoardHttp.ReadString(posting, "descriptionPlain"));
        if (plain.Length > 0) parts.Add(plain);

        if (posting.TryGetProperty("lists", out var lists) && lists.ValueKind == JsonValueKind.Array)
        {
            foreach (var list in lists.EnumerateArray())
            {
                var heading = JobLeadText.Normalize(JobBoardHttp.ReadString(list, "text"));
                if (heading.Length > 0) parts.Add(heading);
                var content = JobLeadText.ToPlainText(JobBoardHttp.ReadString(list, "content"));
                if (content.Length > 0) parts.Add(content);
            }
        }

        var additional = JobLeadText.ToPlainText(JobBoardHttp.ReadString(posting, "additionalPlain"));
        if (additional.Length > 0) parts.Add(additional);

        return JobLeadText.Normalize(string.Join(" ", parts));
    }
}
