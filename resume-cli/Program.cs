using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;
using JobsManage.Utils;
using JobsManage.Control;

var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

if (args.Length == 1 && args[0] == "capabilities")
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        schemaVersion = PipeProtocol.SchemaVersion,
        cliVersion = typeof(PipeProtocol).Assembly.GetName().Version?.ToString(),
        transport = "windows_named_pipe",
        aiInstructions = "../AI-CLI-操作指南.md",
        commands = new[] { "app status", "execute --stdin", "execute --input-file request.json" },
        operations = PipeProtocol.Operations,
        sources = new[] { "zhilian", "job51", "yupao", "boss" },
        supportedSourcesByOperation = new { auth = new[] { "zhilian", "job51", "yupao", "boss" }, jobsSearch = new[] { "zhilian", "job51", "yupao", "boss" }, jobsDetail = new[] { "zhilian", "yupao", "boss" }, applications = new[] { "zhilian", "job51" } },
        discoverySources = JobsManage.Discovery.JobBoardCatalog.SupportedSources,
        offlineCommands = new[] { "jobs discover --source greenhouse --board gitlab --limit 10" }
    }, json));
    return 0;
}

if (args.Length == 0 || args[0] is "help" or "--help")
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        status = "SUCCESS",
        aiInstructions = "../AI-CLI-操作指南.md",
        wpfControl = new[] { "capabilities", "app status", "execute --stdin", "execute --input-file request.json" },
        discovery = new[] { "jobs discover --source greenhouse --board gitlab --limit 10", "jobs discover --source lever --board leverdemo --full" },
        legacyStandaloneBrowser = new[] { "browser open --url https://example.com", "browser session", "browser snapshot", "resume set --file PATH --resume-id default", "resume get --resume-id default", "jobs analyze --job-id ID --file analysis.json" }
    }, json));
    return 0;
}

if (args.Length >= 2 && args[0] == "app" && args[1] == "status")
{
    var request = JsonSerializer.Serialize(new
    {
        schemaVersion = PipeProtocol.SchemaVersion,
        requestId = $"req_{Guid.NewGuid():N}",
        operation = "app.status",
        arguments = new { }
    });
    var response = await WpfControlClient.SendAsync(request);
    Console.WriteLine(response.Json);
    return response.ExitCode;
}

if (args.Length >= 1 && args[0] == "execute")
{
    string requestJson;
    if (args.Contains("--stdin"))
    {
        requestJson = await Console.In.ReadToEndAsync();
    }
    else
    {
        var fileArg = Array.IndexOf(args, "--input-file");
        if (fileArg < 0 || fileArg + 1 >= args.Length)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code = "INVALID_ARGUMENT", message = "请使用 execute --stdin 或 execute --input-file PATH。" }, json));
            return 2;
        }
        try
        {
            requestJson = await File.ReadAllTextAsync(args[fileArg + 1]);
        }
        catch (IOException)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code = "INPUT_FILE_UNAVAILABLE", message = "无法读取请求文件；请确认路径和访问权限。" }, json));
            return 2;
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code = "INPUT_FILE_UNAVAILABLE", message = "无法读取请求文件；请确认路径和访问权限。" }, json));
            return 2;
        }
    }
    if (requestJson.Length > 1024 * 1024)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code = "REQUEST_TOO_LARGE", message = "请求超过 1 MiB。" }, json));
        return 2;
    }
    try
    {
        using var parsedRequest = JsonDocument.Parse(requestJson);
        if (parsedRequest.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
        // 管道协议每行一条消息。把使用缩进的输入文件也编码为单行。
        requestJson = JsonSerializer.Serialize(parsedRequest.RootElement, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }
    catch (JsonException)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code = "INVALID_JSON", message = "请求必须是有效的 JSON 对象。" }, json));
        return 2;
    }
    var response = await WpfControlClient.SendAsync(requestJson, measureTiming: args.Contains("--timings"));
    Console.WriteLine(response.Json);
    return response.ExitCode;
}

// 非平台来源的发现：纯 HTTP 拉取公开 ATS board，不经过 WPF、不需要登录态。
if (args.Length >= 2 && args[0] == "jobs" && args[1] == "discover")
{
    return await DiscoverJobsAsync(args, json);
}

if (args.Length >= 1 && args[0] == "application")
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        status = "FAILED",
        code = "WPF_CONTROL_REQUIRED",
        message = "旧版独立浏览器投递命令已禁用。请使用 execute 调用 WPF 控制通道的 application.prepare/status/submit；它会复用 WPF 登录会话并要求 WPF 用户确认。"
    }, json));
    return 2;
}

var browserSession = args.Length >= 2 && args[0] == "browser" && args[1] == "session";
PlaywrightDriverEnvironment.Configure();
var root = Environment.GetEnvironmentVariable("RESUME_CLI_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ResumeCli");
Directory.CreateDirectory(root);
object result;
int exit = 0;
try
{
    using var gate = new FileStream(Path.Combine(root, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var runner = new Runner(root, json, args);
    result = await runner.Run();
}
catch (CliError e) { result = new { status = e.Status, code = e.Code, message = e.Message }; exit = 2; }
catch (Exception) { result = new { status = "FAILED", code = "OPERATION_FAILED", message = "操作失败。请检查浏览器安装、网络、文件格式，或是否有另一条命令占用会话。错误详情不输出，以免泄露敏感信息。" }; exit = 1; }
if (!(browserSession && ReferenceEquals(result, Runner.SessionFinished)))
    Console.WriteLine(JsonSerializer.Serialize(result, json));
return exit;

/// <summary>
/// jobs discover：直接拉取公开 ATS board（Greenhouse / Lever），不依赖 WPF 与登录态。
/// 输出默认只带摘要；--full 或 --out 才带上 JD 正文，避免长文本灌进模型上下文。
/// </summary>
async Task<int> DiscoverJobsAsync(string[] arguments, JsonSerializerOptions jsonOptions)
{
    string Option(string key)
    {
        var index = Array.IndexOf(arguments, "--" + key);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : "";
    }

    void PrintError(string code, string message, int exitCode = 2)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code, message }, jsonOptions));
    }

    var source = Option("source");
    var boardsText = Option("board") is { Length: > 0 } singleBoard ? singleBoard : Option("boards");
    if (source.Length == 0 || boardsText.Length == 0)
    {
        PrintError("INVALID_ARGUMENT", "用法：jobs discover --source greenhouse --board gitlab [--limit 10] [--max-age-days 30] [--full] [--out FILE]");
        return 2;
    }

    var limit = 10;
    if (Option("limit") is { Length: > 0 } limitText)
    {
        if (!int.TryParse(limitText, out var parsedLimit) || parsedLimit is < 1 or > 200)
        {
            PrintError("INVALID_ARGUMENT", "--limit 需要 1–200 的整数。");
            return 2;
        }
        limit = parsedLimit;
    }

    int? maxAgeDays = null;
    if (Option("max-age-days") is { Length: > 0 } ageText)
    {
        if (!int.TryParse(ageText, out var parsedAge) || parsedAge is < 1 or > 3650)
        {
            PrintError("INVALID_ARGUMENT", "--max-age-days 需要 1–3650 的整数。");
            return 2;
        }
        maxAgeDays = parsedAge;
    }

    var includeFull = arguments.Contains("--full");
    var outputPath = Option("out");

    JobsManage.Discovery.IJobBoardClient client;
    try
    {
        client = JobsManage.Discovery.JobBoardCatalog.Create(source);
    }
    catch (JobsManage.Discovery.JobBoardFetchException ex)
    {
        PrintError(ex.Code, ex.Message);
        return 2;
    }

    var boards = boardsText
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    var leads = new List<JobsManage.Discovery.JobLead>();
    var warnings = new List<string>();
    var failures = new List<object>();
    var fetchedAt = DateTimeOffset.UtcNow;

    foreach (var board in boards)
    {
        try
        {
            var snapshot = await client.FetchAsync(board);
            leads.AddRange(snapshot.Leads);
            warnings.AddRange(snapshot.Warnings.Select(warning => $"{board}: {warning}"));
        }
        catch (JobsManage.Discovery.JobBoardFetchException ex)
        {
            failures.Add(new
            {
                board,
                code = ex.Code,
                message = ex.Message,
                retryable = ex.Retryable,
                retryAfterSeconds = ex.RetryAfterSeconds
            });
        }
    }

    if (leads.Count == 0)
    {
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            status = failures.Count > 0 ? "FAILED" : "SUCCESS",
            source = client.SourceName,
            boards,
            totalFound = 0,
            returned = 0,
            failures = failures.ToArray(),
            warnings = warnings.ToArray()
        }, jsonOptions));
        return failures.Count > 0 ? 1 : 0;
    }

    var deduped = JobsManage.Discovery.JobBoardCatalog.Deduplicate(leads);
    var duplicatesCollapsed = leads.Count - deduped.Count;
    var undated = deduped.Count(lead => lead.PostedAt == null);
    IEnumerable<JobsManage.Discovery.JobLead> filtered = deduped;
    if (maxAgeDays is > 0)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-maxAgeDays.Value);
        filtered = deduped.Where(lead => lead.PostedAt == null || lead.PostedAt >= cutoff);
        if (undated > 0) warnings.Add($"{undated} 条岗位没有发布时间，已保留（无法判断是否过期）。");
        if (client.SourceName == "greenhouse")
            warnings.Add("greenhouse 的 postedAt 是更新时间，--max-age-days 只能作为粗筛。");
    }

    var ordered = filtered
        .OrderByDescending(lead => lead.PostedAt ?? DateTimeOffset.MinValue)
        .ThenBy(lead => lead.Title, StringComparer.Ordinal)
        .ToList();
    var selected = ordered.Take(limit).ToList();

    string? archived = null;
    if (outputPath.Length > 0)
    {
        try
        {
            var fullPath = Path.GetFullPath(outputPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            // 归档带上全部正文，便于人工核对与后续抽取；标准输出仍保持精简。
            await File.WriteAllTextAsync(fullPath, JsonSerializer.Serialize(new
            {
                source = client.SourceName,
                boards,
                fetchedAt,
                totalFound = leads.Count,
                uniqueCount = deduped.Count,
                returned = ordered.Count,
                leads = ordered
            }, new JsonSerializerOptions(jsonOptions) { WriteIndented = true }));
            archived = fullPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add("归档文件写入失败，结果仅在标准输出中。");
        }
    }

    Console.WriteLine(JsonSerializer.Serialize(new
    {
        status = "SUCCESS",
        source = client.SourceName,
        boards,
        fetchedAt,
        totalFound = leads.Count,
        uniqueCount = deduped.Count,
        duplicatesCollapsed,
        returned = selected.Count,
        maxAgeDays,
        archived,
        failures = failures.ToArray(),
        warnings = warnings.ToArray(),
        leads = selected.Select(lead => new
        {
            lead.SourceId,
            lead.ExternalId,
            lead.Company,
            lead.Title,
            lead.Location,
            lead.Remote,
            lead.PostedAt,
            lead.TimestampKind,
            lead.Url,
            lead.Fingerprint,
            descriptionChars = lead.DescriptionText.Length,
            description = includeFull
                ? (lead.DescriptionText.Length <= 6000 ? lead.DescriptionText : lead.DescriptionText[..6000])
                : null
        }).ToArray()
    }, jsonOptions));
    return 0;
}

sealed class CliError(string code, string message, string status = "FAILED") : Exception(message)
{
    public string Code { get; } = code;
    public string Status { get; } = status;
}
sealed class Job
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Company { get; set; } = "";
    public string City { get; set; } = "";
    public string Salary { get; set; } = "";
    public string Description { get; set; } = "";
    public string Url { get; set; } = "";
    public string State { get; set; } = "DISCOVERED";
    public string Decision { get; set; } = "pending";
    public string ResumeId { get; set; } = "default";
    public JsonElement? Analysis { get; set; }
    public Dictionary<string, string> Fields { get; set; } = new();
    public DateTimeOffset? SubmittedAt { get; set; }
}
sealed class Store
{
    public Dictionary<string, Job> Jobs { get; set; } = new();
    public Dictionary<string, string> Resumes { get; set; } = new();
    public string PageUrl { get; set; } = "about:blank";
}
sealed class Runner(string root, JsonSerializerOptions json, string[] args)
{
    public static readonly object SessionFinished = new();
    readonly string file = Path.Combine(root, "state.json");
    Store data = new();
    string Option(string key, string fallback = "")
    {
        var i = Array.IndexOf(args, "--" + key);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }
    string Required(string key) => Option(key) is { Length: > 0 } v ? v : throw new CliError("INVALID_ARGUMENT", "缺少 --" + key);
    void Save()
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data, json));
        File.Move(file + ".tmp", file, true);
    }
    Job GetJob() => data.Jobs.TryGetValue(Required("job-id"), out var j) ? j : throw new CliError("JOB_NOT_FOUND", "岗位 ID 不存在");
    public async Task<object> Run()
    {
        if (File.Exists(file)) data = JsonSerializer.Deserialize<Store>(File.ReadAllText(file), json) ?? throw new CliError("INVALID_STATE", "记录文件损坏");
        var command = string.Join(" ", args.Take(2));
        if (args.Length == 0 || args[0] is "help" or "--help") return new
        {
            status = "SUCCESS",
            aiInstructions = "../AI-CLI-操作指南.md",
            wpfControl = new[] { "capabilities", "app status", "execute --stdin", "execute --input-file request.json" },
            discovery = new[] { "jobs discover --source greenhouse --board gitlab --limit 10", "jobs discover --source lever --board leverdemo --full" },
            legacyStandaloneBrowser = new[] { "browser open --url https://example.com", "browser session", "browser snapshot", "resume set --file PATH --resume-id default", "resume get --resume-id default", "jobs analyze --job-id ID --file analysis.json" }
        };
        if (command == "resume set")
        {
            data.Resumes[Option("resume-id", "default")] = File.ReadAllText(Required("file")); Save();
            return new { status = "SUCCESS", resumeId = Option("resume-id", "default") };
        }
        if (command == "resume get") return data.Resumes.TryGetValue(Option("resume-id", "default"), out var content) ? new { status = "SUCCESS", resumeId = Option("resume-id", "default"), content } : throw new CliError("RESUME_NOT_FOUND", "请先导入纯文本或 Markdown 简历");
        if (command == "jobs analyze")
        {
            var j = GetJob(); Mutable(j);
            var analysis = JsonDocument.Parse(File.ReadAllText(Required("file"))).RootElement.Clone();
            if (analysis.ValueKind != JsonValueKind.Object) throw new CliError("INVALID_ANALYSIS", "分析必须是 JSON 对象");
            j.Analysis = analysis; j.State = "ANALYZED"; Save();
            return new { status = "SUCCESS", job = j, analysisSource = "external_assistant" };
        }
        if (command == "application status") return new { status = "SUCCESS", job = GetJob() };
        if (command == "application decide")
        {
            var j = GetJob(); Mutable(j); var decision = Required("decision");
            if (decision is not ("apply" or "skip" or "pending")) throw new CliError("INVALID_DECISION", "decision 必须为 apply、skip 或 pending");
            j.Decision = decision; j.State = decision == "apply" ? "MATCHED" : "ANALYZED"; Save();
            return new { status = "SUCCESS", job = j };
        }
        if (command is not ("browser login" or "browser open" or "browser session" or "browser snapshot" or "jobs search" or "jobs detail")) throw new CliError("UNKNOWN_COMMAND", "未知命令，请运行 help");
        // 旧独立 CLI 的登录、搜索和详情绑定到暂未开放的平台。
        if (command is "browser login" or "jobs search" or "jobs detail")
            throw new CliError("UNSUPPORTED_SOURCE", "该平台暂未开放，请使用 WPF 的智联或 51job 入口。");
        var candidateUrl = command == "browser open" ? Option("url", "") : data.PageUrl;
        if (Uri.TryCreate(candidateUrl, UriKind.Absolute, out var candidate)
            && (candidate.Host.Equals("zhipin.com", StringComparison.OrdinalIgnoreCase)
                || candidate.Host.EndsWith(".zhipin.com", StringComparison.OrdinalIgnoreCase)))
            throw new CliError("UNSUPPORTED_SOURCE", "该平台暂未开放。");

        Job? target = command == "jobs detail" ? GetJob() : null;
        using var pw = await Playwright.CreateAsync();
        await using var context = await pw.Chromium.LaunchPersistentContextAsync(Path.Combine(root, "browser"), new() { Headless = false });
        var page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync();
        page.SetDefaultTimeout(12000);
        var url = target?.Url ?? data.PageUrl;
        if (command == "browser open")
        {
            var requestedUrl = Required("url");
            if (!Uri.TryCreate(requestedUrl, UriKind.Absolute, out var requestedUri) ||
                requestedUri.Scheme is not ("http" or "https"))
                throw new CliError("INVALID_URL", "--url 必须是有效的 HTTP 或 HTTPS 地址");
            url = requestedUri.AbsoluteUri;
        }
        if (command == "jobs search")
        {
            var city = Option("city", "广州");
            var cities = new Dictionary<string, string> { ["广州"] = "101280100", ["深圳"] = "101280600", ["北京"] = "101010100", ["上海"] = "101020100" };
            var code = cities.GetValueOrDefault(city, city);
            if (!System.Text.RegularExpressions.Regex.IsMatch(code, @"^\d{9}$")) throw new CliError("INVALID_CITY", "支持广州/深圳/北京/上海，其他城市请传 BOSS 九位城市代码");
            url = $"https://www.zhipin.com/web/geek/job?query={Uri.EscapeDataString(Required("keyword"))}&city={code}";
        }
        await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        data.PageUrl = page.Url; Save();
        if (command == "browser login")
        {
            await Task.Delay(TimeSpan.FromSeconds(60));
            return new { status = "NEEDS_HUMAN", message = "已保留登录会话；请运行 browser snapshot 检查。登录窗口开放 60 秒，可再次运行本命令。" };
        }
        if (command == "browser session") return await RunBrowserSession(page);
        var body = await page.Locator("body").InnerTextAsync();
        if (body.Contains("验证码") || body.Contains("安全验证") || page.Url.Contains("/login") || await page.Locator("a.nav-login-btn:visible").CountAsync() > 0)
        {
            if (target != null) { target.State = "NEEDS_HUMAN"; Save(); }
            return new { status = "NEEDS_HUMAN", code = "LOGIN_OR_VERIFICATION", message = "需要手动登录或完成验证，请运行 browser login", page = await Snapshot(page) };
        }
        if (command == "jobs search")
        {
            await page.Locator(".job-card-box").First.WaitForAsync();
            var rows = await page.Locator(".job-card-box").EvaluateAllAsync<JsonElement>("els => els.map(e => { const t=s=>e.querySelector(s)?.innerText||''; return {title:t('.job-name'),company:t('.company-name'),city:t('.job-area'),salary:t('.job-salary'),url:e.querySelector('a[href*=\"/job_detail/\"]')?.href||''}; })");
            var jobs = new List<Job>();
            foreach (var row in rows.EnumerateArray())
            {
                var link = row.GetProperty("url").GetString() ?? "";
                if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Host != "www.zhipin.com" || !uri.AbsolutePath.StartsWith("/job_detail/")) continue;
                var canonical = uri.GetLeftPart(UriPartial.Path);
                var id = "boss_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..24].ToLowerInvariant();
                if (!data.Jobs.TryGetValue(id, out var j)) j = new Job { Id = id, Url = canonical };
                j.Title = row.GetProperty("title").GetString()!; j.Company = row.GetProperty("company").GetString()!;
                j.City = row.GetProperty("city").GetString()!; j.Salary = row.GetProperty("salary").GetString()!;
                data.Jobs[id] = j; jobs.Add(j);
            }
            Save(); return new { status = jobs.Count > 0 ? "SUCCESS" : "NEEDS_HUMAN", jobs, page = await Snapshot(page) };
        }
        if (command == "jobs detail")
        {
            var description = page.Locator(".job-sec-text, .job-detail-box p.desc");
            if (await description.CountAsync() == 0) return new { status = "NEEDS_HUMAN", code = "DETAIL_NOT_FOUND", page = await Snapshot(page) };
            target!.Description = await description.First.InnerTextAsync(); Save();
            return new { status = "SUCCESS", job = target, page = await Snapshot(page) };
        }
        return new { status = "SUCCESS", page = await Snapshot(page) };
    }
    static void Mutable(Job j)
    {
        if (j.State == "SUBMITTED" || j.SubmittedAt != null) throw new CliError("ALREADY_SUBMITTED", "该岗位已投递，禁止重复操作");
        if (j.State == "NEEDS_HUMAN") throw new CliError("HUMAN_REVIEW_REQUIRED", "该岗位需要人工核实，记录不可自动重置", "NEEDS_HUMAN");
    }
    async Task<object> Snapshot(IPage page)
    {
        var fields = await page.Locator("input,textarea,select,[contenteditable=true]").EvaluateAllAsync<JsonElement>("els=>els.map(e=>({tag:e.tagName,type:e.type||'',name:e.name||'',id:e.id||'',placeholder:e.getAttribute('placeholder')||'',required:e.required||false,value:e.type==='password'?'[REDACTED]':(e.value||e.innerText||'')}))");
        // Never return HTML, cookies, headers, hidden fields, or input values in page text.
        var text = await page.Locator("body").EvaluateAsync<string>("e=>{const c=e.cloneNode(true);c.querySelectorAll('input,textarea,select,script,style,[contenteditable=true]').forEach(n=>n.remove());return c.innerText||c.textContent||''}");
        var safeFields = fields.EnumerateArray().Where(f => f.GetProperty("type").GetString() is not ("password" or "hidden")).Select(f => new { tag = f.GetProperty("tag").GetString(), type = f.GetProperty("type").GetString(), name = f.GetProperty("name").GetString(), id = f.GetProperty("id").GetString(), placeholder = f.GetProperty("placeholder").GetString(), required = f.GetProperty("required").GetBoolean() }).ToArray();
        return new { url = new Uri(page.Url).GetLeftPart(UriPartial.Path), title = await page.TitleAsync(), text = text[..Math.Min(text.Length, 16000)], fields = safeFields };
    }

    async Task<object> RunBrowserSession(IPage page)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", @event = "ready", page = await Snapshot(page) }, json));
        while (await Console.In.ReadLineAsync() is { } line)
        {
            try
            {
                using var request = JsonDocument.Parse(line);
                var action = request.RootElement.TryGetProperty("action", out var actionValue) ? actionValue.GetString() : null;
                if (action == "close")
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", @event = "closed" }, json));
                    return SessionFinished;
                }
                if (action == "snapshot")
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", page = await Snapshot(page) }, json));
                    continue;
                }
                if (action == "open")
                {
                    var requestedUrl = request.RootElement.TryGetProperty("url", out var urlValue) ? urlValue.GetString() : null;
                    if (!Uri.TryCreate(requestedUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                        throw new CliError("INVALID_URL", "url 必须是有效的 HTTP 或 HTTPS 地址");
                    await page.GotoAsync(uri.AbsoluteUri, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    data.PageUrl = page.Url;
                    Save();
                    Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", page = await Snapshot(page) }, json));
                    continue;
                }
                throw new CliError("INVALID_ACTION", "action 仅支持 open、snapshot、close");
            }
            catch (CliError e)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { status = e.Status, code = e.Code, message = e.Message }, json));
            }
            catch (Exception)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { status = "FAILED", code = "OPERATION_FAILED", message = "操作失败。请检查网页状态后重试。" }, json));
            }
        }
        return SessionFinished;
    }
}
