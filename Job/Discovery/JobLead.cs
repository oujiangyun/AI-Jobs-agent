using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JobsManage.Discovery;

/// <summary>
/// 统一的外部岗位线索。平台来源之外（公司官网、ATS、招聘邮箱）一律先用它表达，
/// 再决定是否能投递；字段只描述“看到什么”，不代表可以提交申请。
/// </summary>
public sealed record JobLead
{
    /// <summary>命名空间化来源标识，例如 <c>greenhouse:gitlab</c>、<c>lever:acme</c>。</summary>
    public required string SourceId { get; init; }

    /// <summary>来源类型，当前固定为 <c>ats</c>；后续可扩展 <c>company</c>、<c>mail</c>。</summary>
    public string SourceKind { get; init; } = "ats";

    /// <summary>ATS 上的公开 board 标识（Greenhouse/Lever 的 URL 里的那一段）。</summary>
    public required string BoardToken { get; init; }

    /// <summary>来源内部的稳定岗位 ID。</summary>
    public required string ExternalId { get; init; }

    public required string Company { get; init; }

    public required string Title { get; init; }

    public string Location { get; init; } = "";

    /// <summary>缺失表示来源未声明，而不是“不是远程”。</summary>
    public bool? Remote { get; init; }

    /// <summary>来源声明的发布时间；缺失表示该来源不提供。</summary>
    public DateTimeOffset? PostedAt { get; init; }

    /// <summary>
    /// PostedAt 的含义：<c>created</c> 为真实发布时间，<c>updated</c> 为最近更新时间，
    /// <c>unknown</c> 为来源未声明。用错含义会误判岗位是否过期。
    /// </summary>
    public string TimestampKind { get; init; } = "unknown";

    /// <summary>原始岗位链接，仅作弱信号；去重不依赖它。</summary>
    public required string Url { get; init; }

    /// <summary>岗位正文（纯文本）。SPA 页面需要浏览器渲染，这里只承载已拿到手的文本。</summary>
    public string DescriptionText { get; init; } = "";

    /// <summary>同公司 + 同标题 + 同地点的稳定指纹，用于跨轮去重。</summary>
    public required string Fingerprint { get; init; }

    /// <summary>正文内容哈希，用于识别“同一个岗位改过 JD”，不参与去重。</summary>
    public string ContentHash { get; init; } = "";

    public bool HasDescription => !string.IsNullOrWhiteSpace(DescriptionText);
}

/// <summary>文本归一化、指纹与 HTML 清洗。纯 BCL 实现，供 WPF 与 CLI 共用。</summary>
public static partial class JobLeadText
{
    private static readonly Regex TagPattern = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>折叠空白、去首尾空格；不可见字符统一成单个空格。</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return Whitespace.Replace(value, " ").Trim();
    }

    /// <summary>把 HTML（包含被转义一次的 HTML）转成纯文本。</summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        // Greenhouse 的 content 字段是「HTML 再转义」的一层，先解码再剥标签。
        var decoded = System.Net.WebUtility.HtmlDecode(html);
        if (decoded.Contains('<')) decoded = TagPattern.Replace(decoded, " ");
        decoded = decoded.Replace("&nbsp;", " ", StringComparison.OrdinalIgnoreCase);
        decoded = System.Net.WebUtility.HtmlDecode(decoded);
        return Normalize(decoded);
    }

    /// <summary>用于比较的归一化键：忽略大小写、空白、全半角差异。</summary>
    public static string NormalizeKey(string? value)
    {
        var normalized = Normalize(value).Normalize(NormalizationForm.FormKC);
        return normalized.ToLowerInvariant();
    }

    /// <summary>同公司 + 同标题 + 同地点 → 同一指纹；地点为空时只比公司 + 标题。</summary>
    public static string Fingerprint(string company, string title, string? location)
    {
        var raw = string.Join("\u001f",
            NormalizeKey(company), NormalizeKey(title), NormalizeKey(location));
        return "fp_" + ShortHash(raw, 24);
    }

    /// <summary>正文内容哈希：只用于发现“JD 变化”，因此截断且不参与去重。</summary>
    public static string ContentHash(string? description)
    {
        var normalized = NormalizeKey(description);
        if (normalized.Length == 0) return "";
        if (normalized.Length > 4000) normalized = normalized[..4000];
        return "ch_" + ShortHash(normalized, 24);
    }

    private static string ShortHash(string value, int chars)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        var hex = Convert.ToHexString(bytes).ToLowerInvariant();
        return hex.Length <= chars ? hex : hex[..chars];
    }

    /// <summary>把 ATS 提供的毫秒时间戳转成带偏移的时间；非法值返回 null。</summary>
    public static DateTimeOffset? FromUnixMilliseconds(long? milliseconds)
    {
        if (milliseconds is null or <= 0) return null;
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds.Value);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>解析 ISO-8601 时间；失败返回 null 而不是抛异常。</summary>
    public static DateTimeOffset? ParseTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;
    }

    /// <summary>地点里的远程标记；同地点字符串一样，仅作提示。</summary>
    public static bool? DetectRemote(string? location)
    {
        var normalized = NormalizeKey(location);
        if (normalized.Length == 0) return null;
        return normalized.Contains("remote", StringComparison.Ordinal)
            || normalized.Contains("远程", StringComparison.Ordinal)
            || normalized.Contains("anywhere", StringComparison.Ordinal);
    }
}
