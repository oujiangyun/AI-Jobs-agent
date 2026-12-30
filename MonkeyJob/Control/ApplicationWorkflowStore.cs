using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;

namespace MonkeyJob.Control;

internal sealed class ApplicationWorkflowStore
{
    private readonly object _gate = new();
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AIJobsAgent", "cli-workflow.json");
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private WorkflowState _state;
    public bool IsHealthy { get; private set; } = true;

    public ApplicationWorkflowStore()
    {
        try
        {
            _state = File.Exists(_path)
                ? JsonSerializer.Deserialize<WorkflowState>(File.ReadAllText(_path), _json) ?? new()
                : new();
        }
        catch
        {
            _state = new();
            IsHealthy = false;
        }
        var recovered = false;
        foreach (var pending in _state.Applications.Values.Where(x => x.SourceId == "yupao" && x.State == "WAITING_CONFIRM"))
        {
            pending.State = "CANCELLED";
            recovered = true;
        }
        foreach (var application in _state.Applications.Values.Where(x => x.State == "SUBMITTING"))
        {
            application.State = "SUBMISSION_UNCERTAIN";
            application.ErrorCode = "SUBMISSION_UNCERTAIN";
            recovered = true;
        }
        if (recovered)
        {
            lock (_gate) SaveLocked();
        }
    }

    public static string StableJobId(string sourceId, string url)
    {
        var uri = new Uri(url);
        var canonical = $"{sourceId.ToLowerInvariant()}|{uri.GetLeftPart(UriPartial.Path).TrimEnd('/')}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..24].ToLowerInvariant();
        return $"{sourceId.ToLowerInvariant()}_{hash}";
    }

    public StoredJob UpsertJob(string sourceId, string url, string title, string text)
    {
        lock (_gate)
        {
            var id = StableJobId(sourceId, url);
            if (!_state.Jobs.TryGetValue(id, out var job)) job = new StoredJob { Id = id, SourceId = sourceId, Url = new Uri(url).GetLeftPart(UriPartial.Path) };
            job.Title = title;
            job.SearchText = text;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            _state.Jobs[id] = job;
            SaveLocked();
            return job;
        }
    }

    public StoredJob? GetJob(string id)
    {
        lock (_gate) return _state.Jobs.GetValueOrDefault(id);
    }

    public void SaveJob(StoredJob job)
    {
        lock (_gate)
        {
            job.UpdatedAt = DateTimeOffset.UtcNow;
            _state.Jobs[job.Id] = job;
            SaveLocked();
        }
    }

    public StoredApplication CreateApplication(StoredApplication application)
    {
        lock (_gate)
        {
            _state.Applications[application.ApplicationId] = application;
            SaveLocked();
            return application;
        }
    }

    public StoredApplication? GetApplication(string id)
    {
        lock (_gate) return _state.Applications.GetValueOrDefault(id);
    }

    public StoredApplication? FindActiveApplication(string jobId) 
    {
        lock (_gate) return _state.Applications.Values
            .Where(x => x.JobId == jobId && x.State is "WAITING_CONFIRM" or "APPROVED" or "SUBMITTING" or "SUBMISSION_UNCERTAIN")
            .OrderByDescending(x => x.CreatedAt).FirstOrDefault();
    }

    public StoredApplication? FindLatestApplication(string jobId, string? action = null)
    {
        lock (_gate) return _state.Applications.Values
            .Where(x => x.JobId == jobId && (action == null || x.Action == action))
            .OrderByDescending(x => x.CreatedAt).FirstOrDefault();
    }

    public bool IsRecordedSubmitted(string jobId, string? action = null)
    {
        lock (_gate) return _state.Applications.Values.Any(x => x.JobId == jobId && (action == null || x.Action == action)
            && x.State is "SUBMITTED" or "SUBMITTED_UNRECORDED");
    }

    // 只有已确认且带证据的回执可以补写到 WPF 的投递历史。
    public IReadOnlyList<(StoredJob Job, DateTimeOffset SubmittedAt)> GetConfirmedSubmissions(string sourceId)
    {
        lock (_gate)
        {
            return _state.Applications.Values
                .Where(app => app.SourceId == sourceId && app.SubmittedAt.HasValue &&
                    (app.State is "SUBMITTED" or "SUBMITTED_UNRECORDED") &&
                    !string.IsNullOrWhiteSpace(app.Evidence) && _state.Jobs.ContainsKey(app.JobId))
                .Select(app => (_state.Jobs[app.JobId], app.SubmittedAt!.Value))
                .ToArray();
        }
    }

    public void SaveApplication(StoredApplication application)
    {
        lock (_gate)
        {
            _state.Applications[application.ApplicationId] = application;
            SaveLocked();
        }
    }

    private void SaveLocked()
    {
        if (!IsHealthy) throw new InvalidOperationException("The local application state could not be loaded; refusing to overwrite it.");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tempPath = _path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(_state, _json), new UTF8Encoding(false));
        File.Move(tempPath, _path, true);
    }

    private sealed class WorkflowState
    {
        public Dictionary<string, StoredJob> Jobs { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, StoredApplication> Applications { get; set; } = new(StringComparer.Ordinal);
    }
}

internal sealed class StoredJob
{
    public string Id { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string SearchText { get; set; } = "";
    public string Description { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string Salary { get; set; } = "";
    public string Location { get; set; } = "";
    public string Decision { get; set; } = "pending";
    public string? DecisionReason { get; set; }
    public DateTimeOffset? DecisionAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class StoredApplication
{
    public string ApplicationId { get; set; } = "";
    public string JobId { get; set; } = "";
    public string ResumeId { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string Action { get; set; } = "";
    public string State { get; set; } = "";
    public string PreparedUrl { get; set; } = "";
    // 右侧详情面板和独立详情页使用不同的目标核验方式。
    public string? PreparedSurface { get; set; }
    // 绑定当前 WPF 实例中的临时授权，重启后不可沿用。
    public string? AutonomousGrantId { get; set; }
    public string PreparedPageTitle { get; set; } = "";
    public string PreparedCompany { get; set; } = "";
    public string PreparedButtonText { get; set; } = "";
    // 审核时记录附件名称，后续改设置仅影响新申请。
    public string? PreparedAttachmentName { get; set; }
    public string PreparedPageText { get; set; } = "";
    public string? Greeting { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public string? Evidence { get; set; }
    public string? ErrorCode { get; set; }
}
