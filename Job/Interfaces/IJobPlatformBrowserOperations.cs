namespace JobsManage.Interfaces;

/// <summary>操作宿主当前浏览器。平台实现不负责审批、画像判断或申请存储。</summary>
public interface IJobPlatformBrowserOperations
{
    PlatformBrowserSite Site { get; }
    Task<string> GetAuthStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>仅由已接入搜索的服务实现，供宿主按能力分派。</summary>
public interface IJobPlatformSearchOperations : IJobPlatformBrowserOperations
{
    Task OpenSearchAsync(CancellationToken cancellationToken = default);
    Task<PlatformSearchPage> SearchAsync(string keyword, CancellationToken cancellationToken = default);
    Task<PlatformJobCards> ReadJobCardsAsync(int maxResults, bool includeDescriptions, CancellationToken cancellationToken = default);
    Task<PlatformJobCard?> ResolveJobCardAsync(PlatformJobCard card, CancellationToken cancellationToken = default);
    Task<PlatformJobDetail?> GetJobDetailAsync(string jobUrl, CancellationToken cancellationToken = default);
}

public interface IJobPlatformLocationOperations : IJobPlatformBrowserOperations
{
    Task<PlatformLocationSelection> SetLocationAsync(PlatformLocation requested, CancellationToken cancellationToken = default);
    PlatformRegionParameters GetRegionParameters();
}

/// <summary>宿主负责审批和持久化，平台负责核对浏览器目标、点击一次并读取回执。</summary>
public interface IJobPlatformApplicationOperations : IJobPlatformBrowserOperations
{
    Task<PlatformApplicationTarget?> PrepareApplicationAsync(string jobUrl, string cardText, CancellationToken cancellationToken = default);
    Task<PlatformApplicationVerification> VerifyApplicationAsync(string jobUrl, PlatformApplicationTarget prepared,
        CancellationToken cancellationToken = default);
}

public sealed record PlatformApplicationTarget(string PageUrl, string PageTitle, string ButtonText, string Surface,
    string? PreferredAttachmentName = null, Func<bool>? AuthorizeAttachmentSend = null);
public sealed record PlatformApplicationVerification(string? FailureCode, IVerifiedPlatformApplication? Action = null);

/// <summary>与本次核对的浏览器入口绑定的单次操作，须由宿主审批后使用。</summary>
public interface IVerifiedPlatformApplication
{
    Task<string?> SubmitOnceAsync();
}

public sealed record PlatformBrowserSite(string Host, string LoginUrl, string HomeUrl, string CookiePath,
    string AuthSelector, string DisplayName);
public sealed record PlatformLocation(string City, string? District);
public sealed record PlatformRegionParameters(string? CityCode, string? DistrictCode);
public sealed record PlatformLocationSelection(PlatformLocation? Actual, string? FailureStage,
    PlatformRegionParameters? Parameters = null, string? InitialFailureStage = null);
public sealed record PlatformJobDetail(string Title, string Company, string Salary, string Location,
    string Description, bool CanPrepareApplication);

public sealed record PlatformSearchPage(bool RouteConfirmed, bool CardsChanged, int RetryAfterSeconds);
public sealed record PlatformJobCard(string Title, string Url, string Text, string Company, string Salary, string Location,
    string Tags, int? Index, string Description = "");
public sealed record PlatformJobCards(IReadOnlyList<PlatformJobCard> Cards, int UnresolvedCount,
    IReadOnlyDictionary<string, int> Failures, string? ErrorCode = null);

/// <summary>只读取搜索列表，可供初筛，结果没有核验过的 JD 或投递入口。</summary>
public interface IJobPlatformSummaryOperations : IJobPlatformBrowserOperations
{
    Task<PlatformJobSummaries> SearchSummariesAsync(string keyword, string city, int limit, CancellationToken cancellationToken);
}

public sealed record PlatformJobSummaries(IReadOnlyList<PlatformJobSummary> Jobs, string? ErrorCode = null);
public sealed record PlatformJobSummary(string ExternalJobId, string Title, string Company, string Salary,
    string Location, string Tags, string? CandidateUrl);
