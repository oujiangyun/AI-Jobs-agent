using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace JobsManage.Discovery;

/// <summary>发现阶段的失败语义。调用方按 Code 判断能否重试，不要把异常文本直接抛给模型。</summary>
public sealed class JobBoardFetchException : Exception
{
    public JobBoardFetchException(string code, string message, bool retryable = false, int? retryAfterSeconds = null)
        : base(message)
    {
        Code = code;
        Retryable = retryable;
        RetryAfterSeconds = retryAfterSeconds;
    }

    public string Code { get; }
    public bool Retryable { get; }
    public int? RetryAfterSeconds { get; }
}

/// <summary>一次 board 抓取的结果。Warnings 记录可降级的问题（缺发布时间等），不阻断结果。</summary>
public sealed record JobBoardSnapshot(
    string SourceName,
    string BoardToken,
    string SourceId,
    DateTimeOffset FetchedAt,
    IReadOnlyList<JobLead> Leads,
    IReadOnlyList<string> Warnings);

/// <summary>公开岗位板的只读拉取。实现必须是纯 HTTP，不依赖浏览器或登录态。</summary>
public interface IJobBoardClient
{
    /// <summary>来源名，例如 <c>greenhouse</c>。</summary>
    string SourceName { get; }

    /// <summary>可直接试用的公开 board 标识，用于首次验证。</summary>
    string ExampleBoardToken { get; }

    Task<JobBoardSnapshot> FetchAsync(string boardToken, CancellationToken cancellationToken = default);
}

/// <summary>来源注册表。新增 ATS 只需在这里登记，CLI 与 WPF 自动可见。</summary>
public static class JobBoardCatalog
{
    public static IReadOnlyList<string> SupportedSources { get; } = Array.AsReadOnly(new[] { "greenhouse", "lever" });

    public static IJobBoardClient? TryCreate(string? sourceName) => sourceName?.Trim().ToLowerInvariant() switch
    {
        "greenhouse" => new GreenhouseBoardClient(),
        "lever" => new LeverBoardClient(),
        _ => null
    };

    public static IJobBoardClient Create(string? sourceName) =>
        TryCreate(sourceName) ?? throw new JobBoardFetchException("UNSUPPORTED_SOURCE",
            $"不支持的来源：{sourceName}。当前支持 {string.Join("、", SupportedSources)}。");

    /// <summary>按指纹去重，保留首次出现的实例；同一岗位在不同 board 重复发布时只留一条。</summary>
    public static IReadOnlyList<JobLead> Deduplicate(IEnumerable<JobLead> leads)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<JobLead>();
        foreach (var lead in leads)
        {
            if (seen.Add(lead.Fingerprint)) result.Add(lead);
        }
        return result;
    }
}

/// <summary>ATS 公开接口共用的 HTTP 行为：单一连接池、压缩、超时、明确的失败码。</summary>
internal static class JobBoardHttp
{
    private const string UserAgent =
        "AI-Jobs-Agent/1.0 (job discovery; +https://github.com/oujiangyun/AI-Jobs-agent)";

    private static readonly Lazy<HttpClient> SharedClient = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    });

    public static async Task<string> GetStringAsync(string url, string sourceName, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await SharedClient.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JobBoardFetchException("TIMEOUT", $"{sourceName} 请求超时，请稍后重试。", retryable: true);
        }
        catch (HttpRequestException ex)
        {
            throw new JobBoardFetchException("NETWORK_FAILED", $"{sourceName} 网络请求失败：{ex.Message}", retryable: true);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.NotFound)
                throw new JobBoardFetchException("BOARD_NOT_FOUND", $"{sourceName} 上不存在该 board，或已停止公开。");
            if (response.StatusCode is HttpStatusCode.TooManyRequests)
            {
                var retryAfter = (int?)response.Headers.RetryAfter?.Delta?.TotalSeconds;
                throw new JobBoardFetchException("RATE_LIMITED", $"{sourceName} 返回 429，请降低频率后重试。",
                    retryable: true, retryAfterSeconds: retryAfter);
            }
            if (!response.IsSuccessStatusCode)
                throw new JobBoardFetchException("HTTP_" + (int)response.StatusCode,
                    $"{sourceName} 返回 HTTP {(int)response.StatusCode}。", retryable: (int)response.StatusCode >= 500);

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public static JsonDocument ParseJson(string body, string sourceName)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new JobBoardFetchException("INVALID_RESPONSE", $"{sourceName} 返回的不是有效 JSON。");
        }
    }

    public static string ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    public static JsonElement? ReadObject(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    public static long? ReadInt64(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out var number)
            ? number
            : null;
}
