using JobsManage.Interfaces;
using JobsManage.Platforms;
using JobsManage.Control;
using JobsManage.Data;
using JobsManage.Enums;
using JobsManage.Models;
using JobsManage.Utils;
using MonkeyJob.Control;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;

namespace MonkeyJob
{
    public partial class MainWindow
    {
        // 本地 CLI 控制、投递授权和浏览器状态共用同一个 WPF 会话。
        private readonly ApplicationWorkflowStore _applicationWorkflowStore = new();
        private readonly Dictionary<string, ApplicationReviewWindow> _applicationReviewWindows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _approvalNotifications = new(StringComparer.Ordinal);
        private readonly string _controlSessionId = $"session_{Guid.NewGuid():N}";
        // 授权仅保存在当前 WPF 进程。UI 撤销与 CLI 消耗额度共用同一把锁。
        private readonly object _autonomousApplyLock = new();
        private AutonomousApplyGrant? _autonomousApplyGrant;
        private sealed record AutonomousApplyGrant(string Id, DateTimeOffset ExpiresAt, int Remaining);
        private const int AutonomousApplyMinutes = 30;
        // 列表快照仅用于本次搜索。它不具备提交申请所需的岗位标识。
        private readonly Dictionary<string, SearchCardReference> _searchCardReferences = new(StringComparer.Ordinal);
        private sealed record SearchCardReference(Microsoft.Playwright.IPage Page, string PageUrl, string CardSelector, int Index, JsonElement Card);
        private LocalControlServer? _controlServer;

        private void btnAutonomousApply_Click(object sender, RoutedEventArgs e)
        {
            lock (_autonomousApplyLock)
            {
                if (GetActiveAutonomousApplyGrant() != null)
                {
                    _autonomousApplyGrant = null;
                    RefreshAutonomousApplyButton();
                    AppendLog("已撤销 AI 自主投递授权。");
                    return;
                }
            }

            var dialog = new AutonomousApplyGrantWindow(AutonomousApplyMinutes) { Owner = this };
            if (dialog.ShowDialog() != true)
                return;

            // 采用本次确认的额度，提交时仍按实际发起次数扣减。
            var submissionLimit = dialog.SubmissionLimit;
            var expiresAt = DateTimeOffset.UtcNow.AddMinutes(AutonomousApplyMinutes);
            lock (_autonomousApplyLock)
            {
                _autonomousApplyGrant = new(Guid.NewGuid().ToString("N"),
                    expiresAt, submissionLimit);
            }
            RefreshAutonomousApplyButton();
            AppendLog($"已授权本地 CLI 自主投递智联岗位，最多 {submissionLimit} 次。到期时间 {expiresAt.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}。");
        }

        // 调用方持锁读取。过期和用尽额度的授权均不可用于发起点击。
        private AutonomousApplyGrant? GetActiveAutonomousApplyGrant() =>
            _autonomousApplyGrant is { Remaining: > 0 } grant && grant.ExpiresAt > DateTimeOffset.UtcNow ? grant : null;

        private void RefreshAutonomousApplyButton()
        {
            lock (_autonomousApplyLock)
            {
                var grant = GetActiveAutonomousApplyGrant();
                btnAutonomousApply.Content = grant == null ? "授权 AI 自主投递" : $"撤销 AI 自主投递（剩余 {grant.Remaining} 次）";
                // 到期比较仍使用带偏移的时间；界面按 Windows 本地时区呈现。
                btnAutonomousApply.ToolTip = grant == null ? null : $"到期时间 {grant.ExpiresAt.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}";
            }
        }

        private void RevokeAutonomousApplyOnUncertain(StoredApplication application)
        {
            if (application.AutonomousGrantId == null) return;

            lock (_autonomousApplyLock)
            {
                if (_autonomousApplyGrant?.Id != application.AutonomousGrantId) return;
                _autonomousApplyGrant = null;
            }
            Dispatcher.BeginInvoke(RefreshAutonomousApplyButton);
            AppendLog("因本次投递结果待核实，已撤销当前 AI 自主投递授权。");
        }

        private async Task<object> HandleControlRequestAsync(JsonElement request, CancellationToken cancellationToken)
        {
            string? ReadString(JsonElement source, string name) =>
                source.ValueKind == JsonValueKind.Object && source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;

            var requestId = ReadString(request, "requestId");
            var operation = ReadString(request, "operation");
            var requestedVersion = ReadString(request, "schemaVersion");
            var requestedSession = ReadString(request, "sessionId");
            var arguments = request.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object
                ? args
                : default;

            object Reply(string status, object? data, object? error, params string[] allowedActions) => new
            {
                schemaVersion = PipeProtocol.SchemaVersion,
                requestId,
                operationId = (string?)null,
                status,
                data,
                error,
                allowedActions,
                timestamp = DateTimeOffset.Now
            };

            object Fail(string code, string message, bool retryable = false) => Reply("FAILED", null,
                new { code, message, retryable, recoveryActions = Array.Empty<string>() });

            if (request.ValueKind != JsonValueKind.Object || requestedVersion != PipeProtocol.SchemaVersion || string.IsNullOrWhiteSpace(requestId))
                return Fail("INVALID_REQUEST", "请求必须包含支持的 schemaVersion 和 requestId。");
            if (!string.IsNullOrWhiteSpace(requestedSession) && requestedSession != _controlSessionId)
                return Fail("SESSION_NOT_FOUND", "sessionId 不属于当前 WPF 实例；请先运行 app.status。");
            if (string.IsNullOrWhiteSpace(operation))
                return Fail("INVALID_REQUEST", "缺少 operation。");
            if (! _applicationWorkflowStore.IsHealthy && (operation.StartsWith("jobs.", StringComparison.Ordinal) || operation.StartsWith("application.", StringComparison.Ordinal)))
                return Reply("NEEDS_HUMAN", null,
                    new { code = "WORKFLOW_STORE_UNAVAILABLE", message = "本地岗位/申请状态文件无法读取，已停止搜索和投递写入以避免覆盖历史记录。请备份并人工检查 %LOCALAPPDATA%\\AIJobsAgent\\cli-workflow.json。", retryable = false, recoveryActions = new[] { "application.status" } },
                    "application.status");

            var controlStage = "request";
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (operation)
                {
                    case "app.capabilities":
                        return Reply("SUCCESS", new { operations = PipeProtocol.Operations,
                            schemaVersion = PipeProtocol.SchemaVersion,
                            platforms = new[] { "boss", "zhilian", "job51" }.Select(sourceId =>
                            {
                                var browser = ResolveBrowserOperations(sourceId);
                                return new
                                {
                                    sourceId, auth = browser != null,
                                    search = browser is IJobPlatformSearchOperations,
                                    location = browser is IJobPlatformLocationOperations,
                                    application = browser is IJobPlatformApplicationOperations
                                };
                            }).ToArray(),
                            verifiedLocations = new[] { new { sourceId = "zhilian", city = "广州", districts = new[] { "番禺", "海珠" } } }
                        }, null, "app.status", "health.check");

                    case "health.check":
                    {
                        var page = TryGetCurrentBrowserPage();
                        var sourceId = ReadString(arguments, "sourceId") ?? "zhilian";
                        if (!TryResolvePlatform(sourceId, out var platform))
                            return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        AutonomousApplyGrant? grant;
                        lock (_autonomousApplyLock) grant = GetActiveAutonomousApplyGrant();
                        // 健康检查只读当前 WPF 页面和本地状态，不打开浏览器或改变筛选。
                        var locationSelectors = sourceId == "zhilian" && page != null ? SearchSelectors.LoadLocationPicker(sourceId) : default;
                        var hasLocationPicker = locationSelectors.ValueKind == JsonValueKind.Object && page != null;
                        var locationLabel = hasLocationPicker ? page!.Locator(locationSelectors.GetProperty("selectedLabel").GetString()!) : null;
                        var authState = page == null ? "BROWSER_NOT_READY" : await GetAuthStateAsync(page, platform);
                        return Reply("SUCCESS", new
                        {
                            sourceId, sessionId = _controlSessionId,
                            appVersion = GetType().Assembly.GetName().Version?.ToString(), schemaVersion = PipeProtocol.SchemaVersion,
                            browserReady = page != null, authState, workflowStoreHealthy = _applicationWorkflowStore.IsHealthy,
                            locationPickerOpen = hasLocationPicker && await page!.Locator(locationSelectors.GetProperty("dialog").GetString()!).CountAsync() > 0,
                            locationLabel = locationLabel != null && await locationLabel.CountAsync() == 1
                                ? await locationLabel.InnerTextAsync(new() { Timeout = 1000 }) : null,
                            regionParameters = hasLocationPicker ? (ResolveBrowserOperations(sourceId) as IJobPlatformLocationOperations)?.GetRegionParameters() : null,
                            autonomousApply = new { active = grant != null, remaining = grant?.Remaining ?? 0, expiresAt = grant?.ExpiresAt }
                        }, null, "app.status", "auth.status");
                    }

                    case "app.status":
                        AutonomousApplyGrant? activeGrant;
                        lock (_autonomousApplyLock)
                            activeGrant = GetActiveAutonomousApplyGrant();
                        return Reply("SUCCESS", new
                        {
                            sessionId = _controlSessionId,
                            appVersion = GetType().Assembly.GetName().Version?.ToString(),
                            processId = Environment.ProcessId,
                            browserReady = PlaywrightUtil.IsReady,
                            browser = await GetBrowserWindowStatus(),
                            busy = false,
                            autonomousApply = new { active = activeGrant != null, sourceId = "zhilian", remaining = activeGrant?.Remaining ?? 0, expiresAt = activeGrant?.ExpiresAt },
                            sources = new[] { "boss", "zhilian", "job51" }
                        }, null, "browser.status", "browser.window.status", "auth.status", "auth.login.start", "jobs.search", "jobs.detail", "jobs.match", "application.decide", "application.prepare", "application.status");

                    case "browser.status":
                    {
                        return Reply("SUCCESS", await GetBrowserWindowStatus(), null,
                            "browser.window.status", "browser.open", "browser.snapshot", "browser.close", "auth.status", "jobs.search", "jobs.detail", "application.decide", "application.status");
                    }

                    case "browser.window.status":
                    {
                        return Reply("SUCCESS", await GetBrowserWindowStatus(), null,
                            "browser.status", "browser.snapshot", "browser.open", "auth.status");
                    }

                    case "browser.snapshot":
                    {
                        var page = TryGetCurrentBrowserPage();
                        if (page == null) return Reply("NEEDS_HUMAN", null,
                            new { code = "BROWSER_NOT_READY", message = "浏览器尚未打开，请先调用 auth.login.start 或 browser.open。", retryable = true, recoveryActions = new[] { "auth.login.start" } },
                            "browser.open", "auth.login.start");
                        return Reply("SUCCESS", new { sessionId = _controlSessionId, pageVersion = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(), page = await SnapshotControlPageAsync(page) }, null,
                            "browser.open", "auth.status", "jobs.search", "jobs.detail", "application.decide");
                    }

                    case "browser.open":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant();
                        var url = ReadString(arguments, "url");
                        if (!TryResolvePlatform(sourceId, out var platform))
                            return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        if (url != null && (!Uri.TryCreate(url, UriKind.Absolute, out var requestedUri) ||
                            requestedUri.Scheme != Uri.UriSchemeHttps || !IsPlatformHost(platform.Host, requestedUri.Host)))
                            return Fail("INVALID_URL", "url 必须是该招聘来源的 HTTPS 页面。");

                        await PlaywrightUtil.InitAsync();
                        var page = PlaywrightUtil.GetPageObject();
                        await page.GotoAsync(url ?? platform.HomeUrl, new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
                        return Reply("SUCCESS", new { sessionId = _controlSessionId, url = SafePageUrl(page.Url), title = await page.TitleAsync(), loadState = "domcontentloaded", page = await SnapshotControlPageAsync(page) }, null,
                            "browser.snapshot", "auth.status", "jobs.search", "jobs.detail", "application.decide");
                    }

                    case "jobs.location.set":
                    case "jobs.search":
                    {
                        var locationOnly = operation == "jobs.location.set";
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant() ?? "zhilian";
                        var operations = ResolveBrowserOperations(sourceId);
                        if (operations is not IJobPlatformSearchOperations searchOperations)
                            return Fail("UNSUPPORTED_SOURCE", "当前平台尚未接入 CLI 搜索。");
                        var locationOperations = operations as IJobPlatformLocationOperations;

                        if (!locationOnly && arguments.ValueKind == JsonValueKind.Object &&
                            arguments.TryGetProperty("keywords", out var terms))
                        {
                            if (terms.ValueKind != JsonValueKind.Array || terms.GetArrayLength() is < 1 or > 5 ||
                                terms.EnumerateArray().Any(term => term.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(term.GetString())) ||
                                arguments.TryGetProperty("keyword", out _))
                                return Fail("INVALID_ARGUMENT", "keywords 需要 1–5 个非空字符串，且不能与 keyword 同传。");

                            // 智联表单一次只搜一个词。仅合并稳定岗位 ID，避免返回已被下一次搜索作废的引用。
                            var keywords = terms.EnumerateArray().Select(term => term.GetString()!.Trim())
                                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                            var batches = new List<JsonElement[]>();
                            JsonElement? searchError = null;
                            var searchStatus = "SUCCESS";
                            foreach (var term in keywords)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var subRequest = JsonNode.Parse(request.GetRawText())!.AsObject();
                                var subArgs = subRequest["arguments"]!.AsObject();
                                subArgs.Remove("keywords");
                                subArgs["keyword"] = term;
                                subArgs["mode"] = "full";
                                var result = JsonSerializer.SerializeToElement(await HandleControlRequestAsync(
                                    JsonSerializer.SerializeToElement(subRequest), cancellationToken));
                                searchStatus = ReadString(result, "status") ?? "FAILED";
                                if (searchStatus != "SUCCESS")
                                {
                                    searchError = result.TryGetProperty("error", out var error) ? error : null;
                                    break;
                                }
                                batches.Add(result.GetProperty("data").GetProperty("jobs").EnumerateArray()
                                    .Where(job => !string.IsNullOrWhiteSpace(ReadString(job, "jobId"))).ToArray());
                            }
                            var cap = arguments.TryGetProperty("maxResults", out var limit) &&
                                limit.ValueKind == JsonValueKind.Number && limit.TryGetInt32(out var requestedLimit)
                                ? Math.Clamp(requestedLimit, 1, 30) : 15;
                            var merged = Enumerable.Range(0, batches.Select(batch => batch.Length).DefaultIfEmpty().Max())
                                .SelectMany(index => batches.Where(batch => batch.Length > index).Select(batch => batch[index]))
                                .DistinctBy(job => ReadString(job, "jobId")).Take(cap).ToArray();
                            return Reply(searchStatus, new
                            {
                                sourceId, keywords, mode = "full", resultCount = merged.Length, jobs = merged,
                                partial = batches.Count < keywords.Length, completedKeywords = keywords.Take(batches.Count).ToArray()
                            }, searchError, "jobs.detail", "jobs.search");
                        }

                        var keyword = ReadString(arguments, "keyword")?.Trim() ?? "";
                        if (!locationOnly && string.IsNullOrWhiteSpace(keyword))
                            return Fail("INVALID_ARGUMENT", "jobs.search 必须提供非空 keyword。");

                        var legacyCity = ReadString(arguments, "city")?.Trim();
                        PlatformLocation? requestedLocation = null;
                        if (arguments.TryGetProperty("location", out var locationArgument))
                        {
                            if (locationArgument.ValueKind != JsonValueKind.Object || !string.IsNullOrWhiteSpace(legacyCity))
                                return Fail("INVALID_ARGUMENT", "location 必须是对象，且不能与旧 city 参数同时使用。");
                            var requestedCity = ReadString(locationArgument, "city")?.Trim().TrimEnd('市');
                            var requestedDistrict = ReadString(locationArgument, "district")?.Trim().TrimEnd('区', '县');
                            if (string.IsNullOrWhiteSpace(requestedCity) || requestedCity == "不限" ||
                                (locationArgument.TryGetProperty("district", out _) && string.IsNullOrWhiteSpace(requestedDistrict)))
                                return Fail("INVALID_ARGUMENT", "location.city 必须提供具体城市，district 可省略。");
                            requestedLocation = new(requestedCity, requestedDistrict);
                        }
                        if (locationOnly && requestedLocation == null)
                            return Fail("INVALID_ARGUMENT", "jobs.location.set 需要 location.city，可附带 location.district。");

                        var city = requestedLocation?.City ?? legacyCity ?? "不限";
                        var normalizedCity = city.TrimEnd('市');
                        var cityCode = ZhilianEnumsExtensions.GetCityCodeByName(normalizedCity);
                        if (requestedLocation == null && cityCode == "0" && normalizedCity != "不限")
                            return Fail("UNSUPPORTED_CITY", "旧 city 参数支持广州、北京、上海、深圳、武汉、成都和不限。");

                        var mode = ReadString(arguments, "mode")?.Trim() ?? "full";
                        if (mode is not ("full" or "summary"))
                            return Fail("INVALID_ARGUMENT", "mode 支持 full 或 summary。");
                        HashSet<string>? requestedFields = null;
                        if (arguments.TryGetProperty("fields", out var fields))
                        {
                            if (fields.ValueKind != JsonValueKind.Array || fields.EnumerateArray().Any(field => field.ValueKind != JsonValueKind.String))
                                return Fail("INVALID_ARGUMENT", "fields 必须是字符串数组。");
                            requestedFields = fields.EnumerateArray().Select(field => field.GetString()!)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);
                        }

                        _searchCardReferences.Clear();
                        var maxResults = 15;
                        if (arguments.TryGetProperty("maxResults", out var maxElement) && maxElement.ValueKind == JsonValueKind.Number && maxElement.TryGetInt32(out var requestedMax))
                            maxResults = Math.Clamp(requestedMax, 1, 30);

                        controlStage = "search.navigate_home";
                        await searchOperations.OpenSearchAsync(cancellationToken);
                        var page = PlaywrightUtil.GetPageObject();
                        page.SetDefaultTimeout(8000);
                        page.SetDefaultNavigationTimeout(15000);

                        controlStage = "search.find_keyword_input";
                        var keywordInput = page.GetByPlaceholder("搜索职位、公司", new() { Exact = true });
                        if (!locationOnly && await keywordInput.CountAsync() != 1)
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                new { code = "SEARCH_FORM_NOT_FOUND", message = "未找到唯一的智联职位搜索框；请检查页面后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                "browser.snapshot");

                        var selectors = SearchSelectors.Load(sourceId);
                        PlatformLocation? confirmedLocation = null;
                        PlatformRegionParameters? selectedRegionParameters = null;
                        if (requestedLocation != null)
                        {
                            controlStage = "search.select_location";
                            if (locationOperations == null)
                                return Fail("UNSUPPORTED_LOCATION", "当前平台尚未接入地区筛选。");
                            var selection = await locationOperations.SetLocationAsync(requestedLocation, cancellationToken);
                            confirmedLocation = selection.Actual;
                            selectedRegionParameters = selection.Parameters;
                            if (confirmedLocation == null)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, requestedLocation, actualLocation = confirmedLocation, regionParameters = locationOperations?.GetRegionParameters() },
                                    new { code = "LOCATION_NOT_CONFIRMED", stage = selection.FailureStage, initialStage = selection.InitialFailureStage, message = "智联地区未能完成选择或核验；未提交搜索。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.location.set" } },
                                    "browser.snapshot", "jobs.location.set");
                            if (locationOnly)
                                return Reply("SUCCESS", new { sourceId, verified = true, actualLocation = confirmedLocation, regionParameters = selectedRegionParameters, recoveredFrom = selection.InitialFailureStage }, null, "jobs.search");
                        }

                        var citySelectionValue = "";
                        // The current /jobs/ SPA uses a location picker. Its city is
                        // not controlled by the legacy /sou/ route alone, so select
                        // and verify it in the page before submitting the keyword.
                        if (requestedLocation == null && cityCode != "0")
                        {
                            var cityInput = page.GetByPlaceholder("搜索城市名/区县", new() { Exact = true });
                            if (await cityInput.CountAsync() != 1)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                    new { code = "CITY_FILTER_NOT_FOUND", message = "未找到智联城市筛选框；未执行搜索。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");

                            var province = normalizedCity switch
                            {
                                "广州" or "深圳" => "广东",
                                "武汉" => "湖北",
                                "成都" => "四川",
                                "北京" => "北京",
                                "上海" => "上海",
                                _ => ""
                            };
                            controlStage = "search.open_city_filter";
                            var cityFilterOpened = false;
                            if (await cityInput.IsVisibleAsync())
                            {
                                await cityInput.ClickAsync(new Microsoft.Playwright.LocatorClickOptions { Force = true });
                                cityFilterOpened = true;
                            }
                            else if (await ClickUniqueVisibleTextAsync(page, "地区"))
                            {
                                cityFilterOpened = true;
                            }
                            if (cityFilterOpened)
                            {
                                controlStage = "search.select_city_province";
                                if (!await ClickUniqueVisibleTextAsync(page, province))
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                        new { code = "CITY_PROVINCE_NOT_SELECTABLE", message = "智联城市选择器未显示唯一的目标省市；请手动选择城市后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                        "browser.snapshot");
                                if (province != normalizedCity)
                                {
                                    controlStage = "search.select_city_name";
                                    if (!await ClickUniqueVisibleTextAsync(page, normalizedCity))
                                        return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, page = await SnapshotControlPageAsync(page) },
                                            new { code = "CITY_NOT_SELECTABLE", message = "智联城市选择器未显示唯一的目标城市；请手动选择城市后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                            "browser.snapshot");
                                }
                            }
                            else
                            {
                                // The current /jobs/ layout exposes the selected location as
                                // a chip (for example 番禺区) rather than an editable field.
                                // Continue and verify the requested city against each card.
                                await page.Keyboard.PressAsync("Escape");
                            }
                            try { citySelectionValue = (await cityInput.InputValueAsync()).Trim(); } catch { }
                        }

                        // New Zhaopin pages may update the result list in-place and keep
                        // the browser at /jobs/. Capture the existing cards so that a
                        // changed SPA result list can be distinguished from home-page
                        // recommendations without trusting the URL alone.
                        var cardSelector = $"{selectors.GetProperty("resultContainer").GetString()} {selectors.GetProperty("resultItem").GetString()}";
                        var fallbackSelector = selectors.GetProperty("fallbackResultItem").GetString();
                        controlStage = "search.submit_keyword";
                        var search = await searchOperations.SearchAsync(keyword, cancellationToken);
                        var (routeConfirmed, cardsChanged, retryAfterSeconds) = search;
                        if (retryAfterSeconds > 0)
                            return Reply("FAILED", null,
                                new { code = "RATE_LIMITED", message = "智联返回 HTTP 429。请等待后再搜索。", retryable = true, retryAfterSeconds });

                        controlStage = "search.verify_results";
                        var pageUrl = SafePageUrl(page.Url);
                        // 关键词搜索可能重置地区。只返回和点选时相同的地区参数对应的结果。
                        if (selectedRegionParameters != null &&
                            locationOperations?.GetRegionParameters() is { } resultRegion &&
                            resultRegion != selectedRegionParameters)
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, requestedLocation, pageUrl, selectedRegionParameters, resultRegion },
                                new { code = "LOCATION_CHANGED_AFTER_SEARCH", message = "搜索后页面的地区参数发生变化，无法确认搜索结果属于请求地区。", retryable = false });
                        var retainedKeyword = false;
                        try
                        {
                            retainedKeyword = string.Equals(
                                (await keywordInput.InputValueAsync()).Trim(), keyword, StringComparison.OrdinalIgnoreCase);
                        }
                        catch { }
                        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var resultsUri) ||
                            !IsPlatformHost("zhaopin.com", resultsUri.Host) || (!routeConfirmed && (!cardsChanged || !retainedKeyword)))
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                new { code = "SEARCH_RESULTS_UNCONFIRMED", message = "智联页面没有确认搜索结果路由或岗位卡片变化；未返回或保存任何岗位。请检查页面后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                "browser.snapshot");

                        if (routeConfirmed && requestedLocation == null && cityCode != "0")
                        {
                            // Preserve the keyword token generated by Zhaopin. Only
                            // rewrite the documented city segment when it exists.
                            var cityRoutePattern = new System.Text.RegularExpressions.Regex(@"/jl\d+/",
                                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (cityRoutePattern.IsMatch(resultsUri.AbsolutePath))
                            {
                                var cityFilteredPath = cityRoutePattern.Replace(resultsUri.AbsolutePath, $"/jl{cityCode}/", 1);
                                if (!string.Equals(cityFilteredPath, resultsUri.AbsolutePath, StringComparison.OrdinalIgnoreCase))
                                {
                                    var cityFilteredUrl = new UriBuilder(resultsUri) { Path = cityFilteredPath }.Uri.AbsoluteUri;
                                    controlStage = "search.navigate_city_results";
                                    await page.GotoAsync(cityFilteredUrl, new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
                                    await page.WaitForLoadStateAsync(Microsoft.Playwright.LoadState.DOMContentLoaded);
                                    pageUrl = SafePageUrl(page.Url);
                                    if (!Uri.TryCreate(page.Url, UriKind.Absolute, out resultsUri) ||
                                        !resultsUri.AbsolutePath.Contains($"/jl{cityCode}/", StringComparison.OrdinalIgnoreCase))
                                        return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                            new { code = "CITY_ROUTE_NOT_CONFIRMED", message = "智联未确认请求的城市搜索结果；未保存岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                            "browser.snapshot");
                                }
                            }
                            else if (cityCode != "0")
                            {
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                    new { code = "SEARCH_CITY_NOT_CONFIRMED", message = "搜索页路由没有城市标识，无法确认结果符合请求城市；未保存岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");
                            }
                        }

                        controlStage = "search.wait_job_cards";
                        try { await page.Locator($"{cardSelector}, {fallbackSelector}").First.WaitForAsync(new() { Timeout = 8000 }); }
                        catch (TimeoutException) { }

                        // 轻量模式只读取 DOM，列表遮罩不会影响卡片读取。
                        if (mode == "full")
                        {
                            controlStage = "search.dismiss_message_guide";
                            var messageGuide = page.Locator(".im-message-entry-guide__mask:visible");
                            if (await messageGuide.CountAsync() > 0 && !await TryDismissZhilianMessageGuideAsync(messageGuide))
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl },
                                    new { code = "MESSAGE_GUIDE_BLOCKING_SEARCH", message = "智联消息入口引导遮住了岗位列表，请在浏览器关闭引导后重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                    "browser.snapshot", "jobs.search");
                        }

                        controlStage = "search.parse_job_cards";
                        // 将配置作为 JSON 字符串传入，避免 Playwright 对 JsonElement 参数执行不兼容的转换。
                        var jobs = await page.EvaluateAsync<JsonElement>("""
                            ({ maxResults, selectorsJson, cardSelector, fallbackSelector }) => {
                              const selectors = JSON.parse(selectorsJson);
                              const fields = selectors.fields;
                              const cards = Array.from(document.querySelectorAll(cardSelector));
                              const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                              const firstText = (root, selectors) => {
                                for (const selector of selectors) {
                                  const element = root.querySelector(selector);
                                  const value = norm(element?.innerText || element?.textContent);
                                  if (value) return value;
                                }
                                return '';
                              };
                              const safeUrl = root => {
                                const anchor = root.matches?.(fallbackSelector)
                                  ? root : root.querySelector(fields.link.join(","));
                                const raw = anchor?.getAttribute('href') || root.getAttribute('data-url') || root.getAttribute('data-href');
                                if (!raw) return '';
                                try {
                                  const url = new URL(raw, location.href);
                                  return /(^|\.)zhaopin\.com$/i.test(url.hostname) && /(^|\/)(jobdetail|job_detail)\//i.test(url.pathname) ? url.href : '';
                                } catch { return ''; }
                              };
                              if (cards.length) return cards.slice(0, maxResults).map((card, index) => {
                                const lines = (card.innerText || card.textContent || '').split(/\n+/).map(norm).filter(Boolean);
                                return {
                                  index, title: firstText(card, fields.title) || lines[0] || '',
                                  url: safeUrl(card), text: norm(card.innerText || card.textContent).slice(0, 1200),
                                  tags: fields.tags ? firstText(card, fields.tags) : '',
                                  company: firstText(card, fields.company),
                                  salary: firstText(card, fields.salary),
                                  location: firstText(card, fields.location)
                                };
                              }).filter(job => job.title && job.title.length <= 160);

                              // Compatibility fallback for older result pages.
                              const anchors = Array.from(document.querySelectorAll(fallbackSelector));
                              const seen = new Set();
                              const jobs = [];
                              for (const a of anchors) {
                                const url = safeUrl(a);
                                if (!url || seen.has(url)) continue;
                                seen.add(url);
                                const anchorTitle = norm(a.innerText || a.textContent);
                                let node = a;
                                let card = a;
                                for (let i = 0; i < 7 && node.parentElement; i++) {
                                  node = node.parentElement;
                                  const text = (node.innerText || '').replace(/\s+/g, ' ').trim();
                                  if (text.length > 1800) break;
                                  if (text.length >= anchorTitle.length + 20) card = node;
                                }
                                const lines = (card.innerText || '').split(/\n+/).map(norm).filter(Boolean);
                                const title = firstText(card, selectors.fallbackFields.title) || lines[0] || '';
                                if (!title || title.startsWith('查看')) continue;
                                const text = norm(card.innerText || title).slice(0, 1200);
                                jobs.push({
                                  title, url, text, company: firstText(card, selectors.fallbackFields.company),
                                  salary: firstText(card, selectors.fallbackFields.salary),
                                  location: firstText(card, selectors.fallbackFields.location)
                                });
                                if (jobs.length >= maxResults) break;
                              }
                              return jobs;
                            }
                            """, new { maxResults, selectorsJson = selectors.GetRawText(), cardSelector, fallbackSelector });

                        // The new layout renders the list as div.job-card and places the
                        // selected job's full description in div.job-description__content.
                        // When a card has no direct link, select it and read the detail
                        // panel's job URL so every stored ID remains tied to that card.
                        var modernCards = page.Locator(cardSelector);
                        var modernCardCount = Math.Min(await modernCards.CountAsync(), maxResults);
                        var unresolvedJobCount = 0;
                        var cardFailures = new Dictionary<string, int>(StringComparer.Ordinal);
                        if (mode == "full" && modernCardCount > 0)
                        {
                            var expandedJobs = new List<JsonElement>();
                            for (var index = 0; index < modernCardCount; index++)
                            {
                                var card = modernCards.Nth(index);
                                var cardStage = "read_card";
                                JsonElement cardData = default;
                                try
                                {
                                    cardData = await card.EvaluateAsync<JsonElement>("""
                                        (element, fieldsJson) => {
                                          const fields = JSON.parse(fieldsJson);
                                          const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                                          const first = selectors => { for (const selector of selectors) { const e=element.querySelector(selector); const t=norm(e?.innerText||e?.textContent); if(t)return t; } return ''; };
                                          const lines=(element.innerText||element.textContent||'').split(/\n+/).map(norm).filter(Boolean);
                                          const candidates=[...element.querySelectorAll(fields.link.join(","))].map(a=>a.getAttribute('href'));
                                          for (const node of [element,...element.querySelectorAll('[data-url],[data-href],[data-job-url]')])
                                            candidates.push(node.dataset.url,node.dataset.href,node.dataset.jobUrl);
                                          let url='';
                                          for (const raw of candidates.filter(Boolean)) {
                                            try { const u=new URL(raw,location.href); if(u.protocol==='https:'&&/(^|\.)zhaopin\.com$/i.test(u.hostname)&&/(^|\/)(jobdetail|job_detail)\//i.test(u.pathname)){url=u.href;break;} } catch {}
                                          }
                                          const title=first(fields.title)||lines[0]||'';
                                          return {title:/^\d+(?:\.\d+)?(?:[-–]\d+(?:\.\d+)?)?(?:万|元|[kK])(?:[·/].*)?$/.test(title)?'':title,
                                            url,text:norm(element.innerText||element.textContent).slice(0,1200),
                                            company:first(fields.company),salary:first(fields.salary),
                                            location:first(fields.location)};
                                        }
                                        """, selectors.GetProperty("fields").GetRawText(), new() { Timeout = 2500 });
                                    if (!cardData.TryGetProperty("title", out var titleValue) || string.IsNullOrWhiteSpace(titleValue.GetString())) continue;

                                    var directUrl = cardData.TryGetProperty("url", out var directUrlValue) ? directUrlValue.GetString() : null;
                                    var previousDetailUrl = await GetSelectedZhilianJobUrlAsync(page);
                                    var previousDescription = await ReadPanelDescriptionAsync();
                                    var expectedTitle = titleValue.GetString()!;
                                    // 搜索后面板可能已选中首条。先验证岗位标题和链接，避免对旧焦点重复点击。
                                    var panelAlreadyMatches = !string.IsNullOrWhiteSpace(previousDetailUrl) &&
                                        await HasZhilianSelectedTitleAsync(page, expectedTitle) &&
                                        (string.IsNullOrWhiteSpace(directUrl) || SameZhilianJobUrl(directUrl, previousDetailUrl));
                                    if (!panelAlreadyMatches)
                                    {
                                        cardStage = "click_card";
                                        // 优先点击卡片的可见职位标题。整张卡片中心可能落在空白或被浮层覆盖。
                                        var title = card.GetByText(expectedTitle, new() { Exact = true });
                                        var clickTarget = await title.CountAsync() == 1 && await title.IsVisibleAsync() ? title : card;
                                        await clickTarget.ScrollIntoViewIfNeededAsync(new() { Timeout = 1500 });
                                        await clickTarget.ClickAsync(new() { Timeout = 2500 });
                                    }
                                    cardStage = "read_detail";
                                    var selectedDetailUrl = "";
                                    var detailAssociationConfirmed = false;
                                    for (var attempt = 0; attempt < 12; attempt++)
                                    {
                                        selectedDetailUrl = await GetSelectedZhilianJobUrlAsync(page);
                                        if (!string.IsNullOrWhiteSpace(selectedDetailUrl) &&
                                            (string.IsNullOrWhiteSpace(directUrl)
                                                ? (panelAlreadyMatches || !SameZhilianJobUrl(previousDetailUrl, selectedDetailUrl)) &&
                                                  await HasZhilianSelectedTitleAsync(page, expectedTitle)
                                                : SameZhilianJobUrl(directUrl, selectedDetailUrl)))
                                        {
                                            detailAssociationConfirmed = true;
                                            break;
                                        }
                                        await Task.Delay(250, cancellationToken);
                                    }
                                    if (string.IsNullOrWhiteSpace(directUrl) && detailAssociationConfirmed)
                                        directUrl = selectedDetailUrl;
                                    if (string.IsNullOrWhiteSpace(directUrl))
                                    {
                                        RecordCardFailure("panel_identity_missing");
                                        // 详情内容确实更新时，允许返回仅供筛选的候选，保留临时卡片引用。
                                        var unlinked = await ReadPanelDescriptionAsync();
                                        if (unlinked.Length > 0 && unlinked != previousDescription &&
                                            await HasZhilianSelectedTitleAsync(page, expectedTitle))
                                            AddSearchCard(cardData, "", unlinked, index);
                                        continue;
                                    }

                                    var detailText = detailAssociationConfirmed ? await ReadPanelDescriptionAsync() : "";
                                    AddSearchCard(cardData, directUrl, detailText);
                                }
                                catch (Exception ex) when (ex is TimeoutException or Microsoft.Playwright.PlaywrightException)
                                {
                                    // 单张卡片卡住时保留已有稳定链接，继续解析后续结果。
                                    // 仅记录可识别的 Playwright 动作失败原因，不输出页面原文。
                                    var cause = ex.Message.Contains("intercepts pointer events", StringComparison.Ordinal) ? "pointer_intercepted"
                                        : ex.Message.Contains("not visible", StringComparison.Ordinal) ? "not_visible"
                                        : ex.Message.Contains("not stable", StringComparison.Ordinal) ? "not_stable"
                                        : ex.Message.Contains("outside of the viewport", StringComparison.Ordinal) ? "outside_viewport"
                                        : ex.GetType().Name;
                                    RecordCardFailure($"{cardStage}:{cause}");
                                    AppendLog($"智联搜索卡片 {index + 1} 在 {cardStage} 失败（{ex.GetType().Name}）。");
                                    if (cardData.ValueKind == JsonValueKind.Object &&
                                        cardData.GetProperty("title").GetString() is { Length: > 0 } &&
                                        cardData.GetProperty("url").GetString() is { Length: > 0 } verifiedCardUrl)
                                        AddSearchCard(cardData, verifiedCardUrl, "");
                                }
                            }

                            void RecordCardFailure(string stage) =>
                                cardFailures[stage] = cardFailures.GetValueOrDefault(stage) + 1;

                            Task<string> ReadPanelDescriptionAsync() => page.EvaluateAsync<string>("""
                                () => (document.querySelector('.job-description__content')?.innerText||'').replace(/\s+/g,' ').trim().slice(0,6000)
                                """);

                            void AddSearchCard(JsonElement card, string url, string description, int? index = null)
                            {
                                var text = card.GetProperty("text").GetString() ?? "";
                                var location = card.GetProperty("location").GetString();
                                expandedJobs.Add(JsonSerializer.SerializeToElement(new
                                {
                                    title = card.GetProperty("title").GetString(), url, text, description, index,
                                    company = card.GetProperty("company").GetString() ?? "",
                                    salary = card.GetProperty("salary").GetString() ?? "",
                                    location = string.IsNullOrWhiteSpace(location) && requestedLocation == null ? text : location,
                                    combinedText = string.Join(" ", text, description)
                                }));
                            }
                            unresolvedJobCount = modernCardCount - expandedJobs.Count(job => !string.IsNullOrEmpty(ReadString(job, "url")));
                            if (expandedJobs.Count == 0)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, cardFailures, candidates = jobs, page = await SnapshotControlPageAsync(page) },
                                    new { code = "JOB_DETAIL_LINK_NOT_FOUND", message = "已识别智联新版岗位卡片，但未能从卡片或对应详情面板取得稳定岗位链接；未保存岗位，请检查页面结构。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");
                            jobs = JsonSerializer.SerializeToElement(expandedJobs);
                        }

                        if (!routeConfirmed || confirmedLocation != null)
                        {
                            var queryTerms = keyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                            var matchingJobs = new List<JsonElement>();
                            var filterDiagnostics = new List<object>();
                            foreach (var candidate in jobs.EnumerateArray())
                            {
                                var title = candidate.TryGetProperty("title", out var titleElement) ? titleElement.GetString() ?? "" : "";
                                var text = candidate.TryGetProperty("text", out var textElement) ? textElement.GetString() ?? "" : "";
                                var description = candidate.TryGetProperty("description", out var descriptionElement) ? descriptionElement.GetString() ?? "" : "";
                                var combined = candidate.TryGetProperty("combinedText", out var combinedElement) ? combinedElement.GetString() ?? "" : "";
                                var searchable = string.Join(" ", title, text, description, combined);
                                var keywordMatched = routeConfirmed || queryTerms.Any(term => searchable.Contains(term, StringComparison.OrdinalIgnoreCase));
                                var location = candidate.TryGetProperty("location", out var locationElement) ? locationElement.GetString() ?? "" : "";
                                var cityMatched = (confirmedLocation == null && cityCode == "0") ||
                                    location.Contains(normalizedCity, StringComparison.Ordinal);
                                var district = confirmedLocation?.District;
                                var districtMatched = district == null || location.Contains(district, StringComparison.Ordinal);
                                filterDiagnostics.Add(new { title, location, keywordMatched, cityMatched, districtMatched });
                                if (keywordMatched && cityMatched && districtMatched) matchingJobs.Add(candidate);
                            }
                            jobs = JsonSerializer.SerializeToElement(matchingJobs);
                            if (jobs.GetArrayLength() == 0 && filterDiagnostics.Count > 0)
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, requestedLocation, actualLocation = confirmedLocation, regionParameters = selectedRegionParameters, citySelectionValue, pageUrl, candidates = filterDiagnostics, page = await SnapshotControlPageAsync(page) },
                                    new { code = "SEARCH_FILTERS_NOT_CONFIRMED", message = "页面虽有岗位卡片，但无法从卡片确认关键词和城市均匹配；未保存岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                    "browser.snapshot");
                        }

                        if (jobs.GetArrayLength() == 0)
                        {
                            var pageText = await page.Locator("body").InnerTextAsync();
                            if (pageText.Contains("安全验证") || pageText.Contains("滑动验证") || pageText.Contains("访问受限"))
                                return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                    new { code = "VERIFICATION_REQUIRED", message = "智联要求人工完成页面验证；请处理后重新发起搜索。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } },
                                    "browser.snapshot");
                            if (pageText.Contains("暂无") || pageText.Contains("没有找到") || pageText.Contains("无匹配"))
                                return Reply("SUCCESS", new { sourceId, keyword, city, requestedLocation, actualLocation = confirmedLocation, regionParameters = selectedRegionParameters, page = 1, resultCount = 0, jobs = Array.Empty<object>(), pageUrl }, null,
                                    "jobs.search", "browser.snapshot", "auth.status");
                            return Reply("NEEDS_HUMAN", new { sourceId, keyword, city, pageUrl, page = await SnapshotControlPageAsync(page) },
                                new { code = "SEARCH_RESULTS_UNRECOGNIZED", message = "已进入智联搜索页，但没有识别到有效岗位卡片；没有保存无效结果。", retryable = false, recoveryActions = new[] { "browser.snapshot" } },
                                "browser.snapshot");
                        }

                        var storedJobs = new List<object>();
                        var repository = _dataManager?.GetRepository();
                        if (repository == null) return Fail("PERSISTENCE_UNAVAILABLE", "无法读取 WPF 投递历史和黑名单。");
                        var platformId = await repository.GetOrCreatePlatformIdAsync("智联招聘");
                        var history = await LoadZhilianHistoryAsync(repository, platformId);
                        var historicalUrls = history.Select(entry => CanonicalJobUrl(entry.JobUrl)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var blacklist = (await repository.GetBlacklistCompaniesAsync(platformId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var blacklistedUrls = (await repository.GetBlacklistJobsAsync(platformId)).Select(CanonicalJobUrl).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var appliedCompanies = history.Select(entry => NormalizeCompany(entry.CompanyName, entry.Location))
                            .Where(name => name.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var appliedJobs = history.Select(entry => (Company: NormalizeCompany(entry.CompanyName, entry.Location), entry.JobName)).ToHashSet();
                        var excludeAppliedCompanies = arguments.TryGetProperty("excludeAppliedCompanies", out var exclude) && exclude.ValueKind == JsonValueKind.True;
                        foreach (var item in jobs.EnumerateArray())
                        {
                            var url = ReadString(item, "url");
                            var title = ReadString(item, "title");
                            if (string.IsNullOrWhiteSpace(title)) continue;

                            var text = ReadString(item, "text") ?? "";
                            var salary = ReadString(item, "salary") ?? "";
                            var location = ReadString(item, "location") ?? "";
                            var company = NormalizeCompany(ReadString(item, "company") ?? "", location);
                            var canonical = CanonicalJobUrl(url);
                            var companyApplied = company.Length > 0 && appliedCompanies.Contains(company);
                            if (blacklist.Contains(company) || (canonical.Length != 0 && blacklistedUrls.Contains(canonical)) ||
                                (excludeAppliedCompanies && companyApplied))
                                continue;
                            var applied = (canonical.Length != 0 && historicalUrls.Contains(canonical)) ||
                                (company.Length != 0 && appliedJobs.Contains((company, title)));
                            var description = ReadString(item, "description") ?? "";
                            StoredJob? saved = null;
                            string? resultRef = null;
                            if (Uri.TryCreate(url, UriKind.Absolute, out var jobUri) && IsZhilianJobDetailUrl(jobUri) &&
                                jobUri.Scheme == Uri.UriSchemeHttps)
                            {
                                saved = _applicationWorkflowStore.UpsertJob("zhilian", url!, title, text);
                                saved.CompanyName = company;
                                saved.Salary = salary;
                                saved.Location = location;
                                if (mode == "full" && !string.IsNullOrWhiteSpace(description)) saved.Description = description;
                                _applicationWorkflowStore.SaveJob(saved);
                            }
                            else if (item.TryGetProperty("index", out var cardIndex) && cardIndex.ValueKind == JsonValueKind.Number && cardIndex.TryGetInt32(out var index))
                            {
                                resultRef = $"result_{Guid.NewGuid():N}";
                                _searchCardReferences[resultRef] = new(page, page.Url, cardSelector, index, item.Clone());
                            }
                            else
                            {
                                continue;
                            }

                            var data = new Dictionary<string, object?>
                            {
                                ["jobId"] = saved?.Id, ["resultRef"] = resultRef, ["sourceId"] = sourceId,
                                ["title"] = title, ["company"] = company, ["salary"] = salary, ["location"] = location,
                                ["tags"] = ReadString(item, "tags") ?? "", ["url"] = saved?.Url, ["decision"] = saved?.Decision,
                                ["applied"] = applied || (saved != null && _applicationWorkflowStore.IsRecordedSubmitted(saved.Id)),
                                ["companyApplied"] = companyApplied
                            };
                            if (mode == "full")
                            {
                                data["text"] = text;
                                data["description"] = description;
                            }
                            // 保留后续 API 需要的标识，即使调用方裁剪了展示字段。
                            if (requestedFields != null)
                                foreach (var key in data.Keys.Where(key => key is not ("jobId" or "resultRef" or "sourceId" or "applied" or "companyApplied") && !requestedFields.Contains(key)).ToArray())
                                    data.Remove(key);
                            storedJobs.Add(data);
                        }

                        return Reply("SUCCESS", new
                        {
                            sourceId,
                            keyword,
                            city,
                            requestedLocation,
                            actualLocation = confirmedLocation,
                            regionParameters = selectedRegionParameters,
                            mode,
                            page = 1,
                            resultCount = storedJobs.Count,
                            unresolvedJobCount,
                            cardFailures,
                            jobs = storedJobs,
                            pageUrl
                        }, null, "jobs.detail", "application.decide", "application.status", "browser.snapshot", "auth.status");
                    }

                    case "jobs.detail":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        var resultRef = ReadString(arguments, "resultRef")?.Trim();
                        if (string.IsNullOrWhiteSpace(jobId) == string.IsNullOrWhiteSpace(resultRef))
                            return Fail("INVALID_ARGUMENT", "jobs.detail 需要 jobId 或 resultRef，二选一。");

                        StoredJob? job;
                        if (resultRef != null)
                        {
                            if (!_searchCardReferences.TryGetValue(resultRef, out var card))
                                return Fail("SEARCH_RESULT_EXPIRED", "列表引用已经失效，请重新搜索。");
                            controlStage = "detail.resolve_card";
                            job = await ResolveSearchCardAsync(card, cancellationToken);
                            if (job == null)
                                return Reply("NEEDS_HUMAN", new { resultRef },
                                    new { code = "SEARCH_RESULT_NOT_VERIFIED", message = "无法核对列表卡片和右侧详情的对应关系，请重新搜索。", retryable = false, recoveryActions = new[] { "jobs.search" } }, "jobs.search");
                            jobId = job.Id;
                        }
                        else
                        {
                            job = _applicationWorkflowStore.GetJob(jobId!);
                            if (job == null) return Fail("JOB_NOT_FOUND", "未找到该岗位；请重新搜索并使用返回的 jobId。", false);
                        }
                        if (ResolveBrowserOperations(job.SourceId) is not IJobPlatformSearchOperations operations)
                            return Fail("UNSUPPORTED_SOURCE", "当前平台尚未接入 CLI 岗位详情。", false);

                        controlStage = "detail.fetch";
                        var detail = await operations.GetJobDetailAsync(job.Url, cancellationToken);
                        var page = PlaywrightUtil.GetPageObject();
                        if (detail == null)
                            return Reply("NEEDS_HUMAN", new { jobId, page = await SnapshotControlPageAsync(page) },
                                new { code = "DETAIL_NAVIGATION_UNEXPECTED", message = "岗位详情页发生跳转；请检查登录或平台页面后再继续。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.detail" } }, "browser.snapshot");

                        // CLI 控制层保留已核对的搜索摘要和 JD 缓存。
                        if (detail.Title.Length > 0) job.Title = detail.Title;
                        if (detail.Salary.Length > 0) job.Salary = detail.Salary;
                        if (detail.Location.Length > 0) job.Location = detail.Location;
                        job.CompanyName = NormalizeCompany(detail.Company.Length > 0 ? detail.Company : job.CompanyName, job.Location);
                        var descriptionSource = string.IsNullOrWhiteSpace(job.Description) ? "none" : "cache";
                        if (!string.IsNullOrWhiteSpace(detail.Description))
                        {
                            job.Description = detail.Description;
                            descriptionSource = "fetched";
                        }
                        _applicationWorkflowStore.SaveJob(job);
                        return Reply(descriptionSource == "none" ? "NEEDS_HUMAN" : "SUCCESS", new
                        {
                            jobId = job.Id, sourceId = job.SourceId, title = job.Title, company = job.CompanyName,
                            salary = job.Salary, location = job.Location, url = job.Url,
                            description = job.Description, descriptionSource, canPrepareApplication = detail.CanPrepareApplication,
                            page = await SnapshotControlPageAsync(page)
                        }, descriptionSource == "none" ? new
                        {
                            code = "DESCRIPTION_REQUIRED", message = "智联页面未返回可核对的岗位描述。", retryable = false,
                            recoveryActions = new[] { "browser.snapshot", "jobs.search" }
                        } : null, descriptionSource == "none" ? new[] { "browser.snapshot", "jobs.search" }
                            : new[] { "application.decide", "application.prepare", "browser.snapshot", "application.status" });
                    }

                    case "jobs.match":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        if (string.IsNullOrWhiteSpace(jobId))
                            return Fail("INVALID_ARGUMENT", "jobs.match 需要已核对的 jobId。");
                        var job = _applicationWorkflowStore.GetJob(jobId);
                        if (job == null)
                            return Fail("JOB_NOT_FOUND", "未找到该岗位，请重新搜索。");
                        if (string.IsNullOrWhiteSpace(job.Description))
                            return Fail("MISSING_JOB_DESCRIPTION", "岗位描述为空，请先执行 jobs.detail。");
                        if (_resumeProfileAIService == null)
                            return Fail("MODEL_UNAVAILABLE", "WPF 的简历画像服务尚未就绪，请查看 WPF 日志。", true);

                        // 复用 WPF 的已保存画像和筛选设置。匹配只返回建议，不写入投递决定。
                        var match = await _resumeProfileAIService.CheckJobAsync(job.SearchText, job.Title,
                            job.Description, "", string.Join(",", _appConfig.FilterKeywords), cancellationToken);
                        return match.Status switch
                        {
                            JobMatchStatus.Matched or JobMatchStatus.NeedsReview or JobMatchStatus.NotMatched =>
                                Reply("SUCCESS", new { jobId, status = match.Status.ToString(), reason = match.Reason }, null, "application.decide"),
                            _ => Reply("FAILED", null, new
                            {
                                code = match.Status.ToString(),
                                message = match.Reason,
                                retryable = match.Status == JobMatchStatus.ModelUnavailable,
                                recoveryActions = Array.Empty<string>()
                            })
                        };
                    }

                    case "application.decide":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        var decision = ReadString(arguments, "decision")?.Trim().ToLowerInvariant();
                        var reason = ReadString(arguments, "reason")?.Trim();
                        var prepareNow = arguments.ValueKind == JsonValueKind.Object &&
                            arguments.TryGetProperty("prepare", out var autoPrepare) && autoPrepare.ValueKind == JsonValueKind.True;
                        if (prepareNow && decision != "apply")
                            return Fail("INVALID_ARGUMENT", "prepare=true 只支持 decision=apply。");
                        if (string.IsNullOrWhiteSpace(jobId) || decision is not ("apply" or "skip" or "pending"))
                            return Fail("INVALID_ARGUMENT", "application.decide 需要 jobId，decision 只能是 apply、skip 或 pending。");
                        var job = _applicationWorkflowStore.GetJob(jobId);
                        if (job == null) return Fail("JOB_NOT_FOUND", "未找到岗位；请重新搜索并使用返回的 jobId。", false);
                        if (decision == "apply" && string.IsNullOrWhiteSpace(job.Description))
                            return Fail("DESCRIPTION_REQUIRED", "请先调用 jobs.detail 获取岗位描述，再做投递决定。");
                        if (_applicationWorkflowStore.IsRecordedSubmitted(jobId)) return Fail("ALREADY_SUBMITTED", "岗位已成功提交，不能修改筛选决策。", false);
                        if (_applicationWorkflowStore.FindActiveApplication(jobId) != null) return Fail("APPLICATION_IN_PROGRESS", "该岗位已有准备中、待确认或待核实的申请；请先查询 application.status。", false);
                        job.Decision = decision;
                        job.DecisionReason = string.IsNullOrWhiteSpace(reason) ? null : reason[..Math.Min(reason.Length, 1000)];
                        job.DecisionAt = DateTimeOffset.UtcNow;
                        _applicationWorkflowStore.SaveJob(job);
                        // 合并决定与准备，仍使用相同的审核入口。
                        if (prepareNow)
                        {
                            var prepareRequest = JsonNode.Parse(request.GetRawText())!.AsObject();
                            prepareRequest["operation"] = "application.prepare";
                            return await HandleControlRequestAsync(JsonSerializer.SerializeToElement(prepareRequest), cancellationToken);
                        }
                        return Reply("SUCCESS", new { jobId, decision = job.Decision, reason = job.DecisionReason, decidedAt = job.DecisionAt }, null,
                            decision == "apply" ? new[] { "jobs.detail", "application.prepare", "application.status" } : new[] { "jobs.search", "jobs.detail", "application.decide" });
                    }

                    case "application.prepare":
                    {
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        if (string.IsNullOrWhiteSpace(jobId)) return Fail("INVALID_ARGUMENT", "application.prepare 必须提供 jobId。");
                        var job = _applicationWorkflowStore.GetJob(jobId);
                        if (job == null) return Fail("JOB_NOT_FOUND", "未找到该岗位；请重新搜索并使用返回的 jobId。", false);
                        if (job.SourceId != "zhilian") return Fail("UNSUPPORTED_ACTION", "当前只接入智联招聘的正式简历投递动作。", false);
                        if (job.Decision != "apply") return Fail("DECISION_REQUIRED", "请先调用 application.decide 将该岗位标记为 apply；该决策本身不会投递。", false);
                        if (_applicationWorkflowStore.IsRecordedSubmitted(jobId)) return Fail("ALREADY_SUBMITTED", "该岗位已有本地成功记录，禁止重复投递。", false);
                        var existing = _applicationWorkflowStore.FindActiveApplication(jobId);
                        if (existing?.State == "WAITING_CONFIRM" && existing.ExpiresAt <= DateTimeOffset.UtcNow)
                        {
                            existing.State = "EXPIRED";
                            _applicationWorkflowStore.SaveApplication(existing);
                            existing = null;
                        }
                        if (existing != null)
                            return Reply(existing.State == "WAITING_CONFIRM" ? "WAITING_CONFIRM" : existing.State == "APPROVED" ? "SUCCESS" : "NEEDS_HUMAN",
                                new { applicationId = existing.ApplicationId, jobId, state = existing.State, expiresAt = existing.ExpiresAt }, null,
                                existing.State == "WAITING_CONFIRM" ? new[] { "application.status" } : new[] { "application.status" });

                        controlStage = "application.locate_target";
                        await PlaywrightUtil.InitAsync();
                        var page = PlaywrightUtil.GetPageObject();
                        var platform = ResolvePlatform(job.SourceId)!;
                        var authState = await GetAuthStateAsync(page, platform);
                        if (authState != "AUTHENTICATED") return Reply("NEEDS_HUMAN", new { jobId, authState },
                            new { code = authState == "NEEDS_LOGIN" ? "LOGIN_REQUIRED" : "AUTH_NOT_CONFIRMED", message = "智联登录状态未能明确确认；请在 WPF 完成登录并重试。", retryable = false, recoveryActions = new[] { "auth.login.start", "auth.status", "browser.snapshot" } }, "auth.login.start", "auth.status");

                        if (ResolveBrowserOperations(job.SourceId) is not IJobPlatformApplicationOperations operations)
                            return Fail("UNSUPPORTED_SOURCE", "当前平台尚未接入 CLI 投递。");
                        var target = await operations.PrepareApplicationAsync(job.Url, job.SearchText, cancellationToken);
                        if (target == null)
                            return Reply("NEEDS_HUMAN", new { jobId, page = await SnapshotControlPageAsync(page) },
                                new { code = "APPLY_TARGET_UNVERIFIED", message = "无法核对目标岗位及唯一可用的投递按钮；未准备申请。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } }, "browser.snapshot", "jobs.search");

                        var surface = target.Surface;
                        if (await GetAuthStateAsync(page, platform) != "AUTHENTICATED")
                            return Fail("AUTH_NOT_CONFIRMED", "目标页面登录状态未确认；未准备申请。", false);

                        var repository = _dataManager?.GetRepository();
                        if (repository == null) return Fail("PERSISTENCE_UNAVAILABLE", "无法访问投递记录数据库，已停止准备。", true);
                        var platformId = await repository.GetOrCreatePlatformIdAsync("智联招聘");
                        job.CompanyName = NormalizeCompany(job.CompanyName, job.Location);
                        if (await repository.IsCompanyInBlacklistAsync(platformId, job.CompanyName) ||
                            await repository.IsJobInBlacklistAsync(platformId, job.Url))
                            return Fail("BLACKLISTED", "岗位或公司位于 WPF 黑名单。");
                        if (await IsAlreadyAppliedAsync(repository, platformId, job))
                            return Fail("ALREADY_SUBMITTED", "数据库中已有该岗位或同公司同职位的投递记录，禁止重复投递。", false);

                        var requestsAutonomousGrant = arguments.TryGetProperty("useAutonomousGrant", out var grantOption)
                            && grantOption.ValueKind == JsonValueKind.True;
                        AutonomousApplyGrant? grant = null;
                        if (requestsAutonomousGrant)
                        {
                            if (requestedSession != _controlSessionId)
                                return Fail("SESSION_REQUIRED", "自主投递请求必须带上当前 app.status 返回的 sessionId。");

                            lock (_autonomousApplyLock)
                                grant = GetActiveAutonomousApplyGrant();
                            if (grant == null)
                                return Fail("AUTONOMOUS_GRANT_REQUIRED", "请先在 WPF 开启 AI 自主投递授权，或改用逐条审核。");
                        }

                        var application = new StoredApplication
                        {
                            ApplicationId = $"app_{Guid.NewGuid():N}", JobId = jobId, SourceId = job.SourceId,
                            ResumeId = "platform_default", Action = "zhilian.submit_resume",
                            State = grant == null ? "WAITING_CONFIRM" : "APPROVED",
                            AutonomousGrantId = grant?.Id, ApprovedAt = grant == null ? null : DateTimeOffset.UtcNow,
                            PreparedUrl = target.PageUrl, PreparedSurface = surface,
                            PreparedPageTitle = target.PageTitle, PreparedButtonText = target.ButtonText,
                            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15)
                        };
                        _applicationWorkflowStore.CreateApplication(application);
                        if (grant != null)
                        {
                            AppendLog($"AI 自主投递已准备：{job.CompanyName} - {job.Title}");
                            return Reply("SUCCESS", new
                            {
                                applicationId = application.ApplicationId, jobId, state = application.State,
                                surface, approvalMode = "autonomous", expiresAt = application.ExpiresAt
                            }, null, "application.submit", "application.status");
                        }

                        var safePreview = $"{job.Title}\n{job.CompanyName}\n{job.Salary}\n{job.Location}\n\n{job.Description}";
                        if (safePreview.Length > 5000) safePreview = safePreview[..5000] + "…";
                        await Dispatcher.InvokeAsync(() =>
                        {
                            var review = new ApplicationReviewWindow(job.Title, job.CompanyName, "智联招聘",
                                "点击“立即投递”，向企业提交智联账号当前默认在线简历。",
                                "智联账号当前默认在线简历（不是本地简历文件）", job.Url, safePreview, application.ExpiresAt, approved =>
                                {
                                    var stillValid = application.ExpiresAt > DateTimeOffset.UtcNow;
                                    application.State = approved && stillValid ? "APPROVED" : approved ? "EXPIRED" : "CANCELLED";
                                    application.ApprovedAt = approved && stillValid ? DateTimeOffset.UtcNow : null;
                                    _applicationWorkflowStore.SaveApplication(application);
                                    AppendLog(approved && stillValid ? $"用户已批准岗位投递准备：{job.CompanyName} - {job.Title}" : approved ? "岗位确认窗口已过期；未授予提交权限。" : $"用户取消岗位投递：{job.CompanyName} - {job.Title}");
                                }) { Owner = this };
                            _applicationReviewWindows[application.ApplicationId] = review;
                            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            _approvalNotifications[application.ApplicationId] = completion;
                            review.Closed += (_, _) =>
                            {
                                _applicationReviewWindows.Remove(application.ApplicationId);
                                _approvalNotifications.Remove(application.ApplicationId);
                                completion.TrySetResult();
                            };
                            review.Show();
                            BringApprovalToFront(review);
                        });
                        return Reply("WAITING_CONFIRM", new
                        {
                            applicationId = application.ApplicationId, jobId, state = application.State,
                            action = application.Action, surface = application.PreparedSurface, resume = new { source = "zhilian_account", selection = "platform_default" },
                            expiresAt = application.ExpiresAt, reviewWindow = "WPF 用户确认窗口已打开"
                        }, null, "application.waitForDecision", "application.status");
                    }

                    case "application.cancel":
                    {
                        var applicationId = ReadString(arguments, "applicationId")?.Trim();
                        if (string.IsNullOrWhiteSpace(applicationId))
                            return Fail("INVALID_ARGUMENT", "application.cancel 需要 applicationId。");
                        var application = _applicationWorkflowStore.GetApplication(applicationId);
                        if (application == null)
                            return Fail("APPLICATION_NOT_FOUND", "未找到申请记录。");
                        // 用 UI 调度器和确认窗口串行处理，避免撤销和用户审批同时写状态。
                        var cancelled = await Dispatcher.InvokeAsync(() =>
                        {
                            if (application.State == "CANCELLED") return true;
                            if (application.State != "WAITING_CONFIRM") return false;
                            if (_applicationReviewWindows.TryGetValue(applicationId, out var review))
                                review.Close();
                            if (application.State == "WAITING_CONFIRM")
                            {
                                application.State = "CANCELLED";
                                _applicationWorkflowStore.SaveApplication(application);
                            }
                            return true;
                        });
                        return cancelled
                            ? Reply("SUCCESS", new { applicationId, application.JobId, state = application.State }, null, "application.status", "application.prepare")
                            : Fail("APPLICATION_NOT_CANCELLABLE", "只有待用户确认的申请可以取消。");
                    }

                    case "application.waitForDecision":
                    case "application.status":
                    {
                        var waiting = operation == "application.waitForDecision";
                        var applicationId = (ReadString(arguments, "applicationId") ?? ReadString(arguments, "appId"))?.Trim();
                        if (waiting && string.IsNullOrWhiteSpace(applicationId))
                            return Fail("INVALID_ARGUMENT", "application.waitForDecision 需要 applicationId。");
                        var jobId = ReadString(arguments, "jobId")?.Trim();
                        var application = !string.IsNullOrWhiteSpace(applicationId)
                            ? _applicationWorkflowStore.GetApplication(applicationId)
                            : !string.IsNullOrWhiteSpace(jobId) ? _applicationWorkflowStore.FindLatestApplication(jobId) : null;
                        if (application == null) return Fail("APPLICATION_NOT_FOUND", "未找到该申请记录，请先调用 application.prepare。", false);
                        var timedOut = false;
                        if (waiting && application.State == "WAITING_CONFIRM")
                        {
                            var timeout = 60;
                            if (arguments.TryGetProperty("timeout", out var seconds) &&
                                (seconds.ValueKind != JsonValueKind.Number || !seconds.TryGetInt32(out timeout) || timeout is < 1 or > 120))
                                return Fail("INVALID_ARGUMENT", "timeout 必须是 1 到 120 秒。");
                            var approval = await Dispatcher.InvokeAsync(() =>
                            {
                                if (_applicationReviewWindows.TryGetValue(application.ApplicationId, out var review))
                                    BringApprovalToFront(review);
                                return _approvalNotifications.GetValueOrDefault(application.ApplicationId)?.Task;
                            });
                            var remaining = application.ExpiresAt - DateTimeOffset.UtcNow;
                            if (approval == null && remaining > TimeSpan.Zero && application.State == "WAITING_CONFIRM")
                                return Reply("NEEDS_HUMAN", new { applicationId = application.ApplicationId, state = application.State },
                                    new { code = "REVIEW_WINDOW_UNAVAILABLE", message = "待审记录没有对应窗口，请取消这笔准备后重新发起。", retryable = false },
                                    "application.cancel", "application.status");
                            if (approval != null && remaining > TimeSpan.Zero)
                            {
                                var duration = TimeSpan.FromSeconds(Math.Min(timeout, remaining.TotalSeconds));
                                try { await approval.WaitAsync(duration, cancellationToken); }
                                catch (TimeoutException) { timedOut = true; }
                            }
                        }
                        if (application.State == "WAITING_CONFIRM" && application.ExpiresAt <= DateTimeOffset.UtcNow)
                        {
                            application.State = "EXPIRED";
                            _applicationWorkflowStore.SaveApplication(application);
                        }
                        timedOut = timedOut && application.State == "WAITING_CONFIRM";
                        return Reply(application.State == "WAITING_CONFIRM" ? "WAITING_CONFIRM" : application.State is "NEEDS_HUMAN" or "SUBMISSION_UNCERTAIN" ? "NEEDS_HUMAN" : "SUCCESS",
                            new { applicationId = application.ApplicationId, jobId = application.JobId, sourceId = application.SourceId, action = application.Action, surface = application.PreparedSurface, approvalMode = application.AutonomousGrantId == null ? "manual" : "autonomous", state = application.State, createdAt = application.CreatedAt, expiresAt = application.ExpiresAt, approvedAt = application.ApprovedAt, submittedAt = application.SubmittedAt, evidence = application.Evidence, errorCode = application.ErrorCode, timedOut }, null,
                            application.State == "APPROVED" ? new[] { "application.submit", "application.status" } : new[] { "application.status" });
                    }

                    case "application.submit":
                    {
                        var applicationId = ReadString(arguments, "applicationId")?.Trim();
                        if (string.IsNullOrWhiteSpace(applicationId)) return Fail("INVALID_ARGUMENT", "application.submit 必须提供 applicationId。");
                        var application = _applicationWorkflowStore.GetApplication(applicationId);
                        if (application == null) return Fail("APPLICATION_NOT_FOUND", "未找到申请记录。", false);
                        if (application.State is "SUBMITTED" or "SUBMITTED_UNRECORDED")
                        {
                            var submittedJob = _applicationWorkflowStore.GetJob(application.JobId);
                            return Reply("FAILED", new
                            {
                                applicationId, jobId = application.JobId, state = application.State, duplicate = true,
                                jobTitle = submittedJob?.Title, company = submittedJob?.CompanyName, url = submittedJob?.Url,
                                submittedAt = application.SubmittedAt, evidence = application.Evidence
                            }, new { code = "ALREADY_SUBMITTED", message = "该申请已成功提交。", retryable = false, recoveryActions = new[] { "application.status" } },
                                "application.status");
                        }
                        if (application.State != "APPROVED") return Fail("APPROVAL_REQUIRED", "该申请尚未获得 WPF 审核或临时自主投递授权。", false);
                        if (application.AutonomousGrantId != null && requestedSession != _controlSessionId)
                            return Fail("SESSION_REQUIRED", "自主投递提交必须带上当前 app.status 返回的 sessionId。");
                        if (application.ExpiresAt <= DateTimeOffset.UtcNow)
                        {
                            application.State = "EXPIRED"; _applicationWorkflowStore.SaveApplication(application);
                            return Fail("CONFIRMATION_EXPIRED", "确认已过期，请重新打开岗位并准备申请。", false);
                        }
                        var job = _applicationWorkflowStore.GetJob(application.JobId);
                        if (job?.Decision != "apply")
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "DECISION_CHANGED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = application.JobId },
                                new { code = "DECISION_CHANGED", message = "岗位筛选决策已不再是 apply；未执行提交，请重新核对。", retryable = false, recoveryActions = new[] { "application.status", "application.decide" } }, "application.status", "application.decide");
                        }
                        var page = TryGetCurrentBrowserPage();
                        if (page == null || SafePageUrl(page.Url) != application.PreparedUrl)
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "PAGE_CHANGED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = application.JobId },
                                new { code = "PAGE_CHANGED", message = "批准后页面已变化；未点击投递，请重新核对岗位。", retryable = false, recoveryActions = new[] { "browser.snapshot", "jobs.search" } }, "browser.snapshot");
                        }
                        var platform = ResolvePlatform(application.SourceId)!;
                        if (await GetAuthStateAsync(page, platform) != "AUTHENTICATED")
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "LOGIN_REQUIRED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = application.JobId },
                                new { code = "LOGIN_REQUIRED", message = "登录状态已失效，未点击投递按钮。", retryable = false, recoveryActions = new[] { "auth.login.start", "application.status" } }, "auth.login.start", "application.status");
                        }
                        var repository = _dataManager?.GetRepository();
                        if (repository == null) return Fail("PERSISTENCE_UNAVAILABLE", "无法检查重复投递记录，已停止操作。", false);
                        var platformId = await repository.GetOrCreatePlatformIdAsync("智联招聘");
                        if (await repository.IsCompanyInBlacklistAsync(platformId, NormalizeCompany(job.CompanyName, job.Location)) ||
                            await repository.IsJobInBlacklistAsync(platformId, job.Url))
                            return Fail("BLACKLISTED", "岗位或公司位于 WPF 黑名单。");
                        if (await IsAlreadyAppliedAsync(repository, platformId, job))
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "ALREADY_SUBMITTED"; _applicationWorkflowStore.SaveApplication(application);
                            return Fail("ALREADY_SUBMITTED", "数据库中已存在该岗位的投递记录，未再次提交。", false);
                        }
                        if (ResolveBrowserOperations(job.SourceId) is not IJobPlatformApplicationOperations operations)
                            return Fail("UNSUPPORTED_SOURCE", "当前平台尚未接入 CLI 投递。");
                        var verification = await operations.VerifyApplicationAsync(job.Url, new(
                            application.PreparedUrl, application.PreparedPageTitle, application.PreparedButtonText,
                            application.PreparedSurface), cancellationToken);
                        if (verification.FailureCode == "RECEIPT_ALREADY_VISIBLE")
                            return Fail("RECEIPT_ALREADY_VISIBLE", "当前页面已有投递回执，请关闭回执并核对岗位后再继续。");
                        if (verification.Action is not { } verifiedAction)
                        {
                            application.State = "NEEDS_HUMAN"; application.ErrorCode = "FORM_CHANGED"; _applicationWorkflowStore.SaveApplication(application);
                            return Reply("NEEDS_HUMAN", new { applicationId },
                                new { code = "FORM_CHANGED", message = "投递按钮或页面标题与审核时不一致，未提交。", retryable = false, recoveryActions = new[] { "jobs.detail", "application.prepare" } }, "jobs.detail");
                        }

                        Task<string?> receiptTask;
                        // 在点击前原子校验与消耗额度。提交结果不明时也不会退还额度。
                        lock (_autonomousApplyLock)
                        {
                            var grant = GetActiveAutonomousApplyGrant();
                            if (application.AutonomousGrantId != null && grant?.Id != application.AutonomousGrantId)
                            {
                                application.State = "EXPIRED";
                                application.ErrorCode = "AUTONOMOUS_GRANT_INACTIVE";
                                _applicationWorkflowStore.SaveApplication(application);
                                return Fail("AUTONOMOUS_GRANT_INACTIVE", "自主投递授权已失效、撤销或额度用尽，未点击投递。");
                            }

                            application.State = "SUBMITTING";
                            _applicationWorkflowStore.SaveApplication(application);
                            if (application.AutonomousGrantId != null && grant != null)
                                _autonomousApplyGrant = grant with { Remaining = grant.Remaining - 1 };
                            receiptTask = verifiedAction.SubmitOnceAsync();
                        }
                        if (application.AutonomousGrantId != null)
                            Dispatcher.BeginInvoke(RefreshAutonomousApplyButton);
                        var successText = await receiptTask;
                        if (successText is null)
                        {
                            application.State = "SUBMISSION_UNCERTAIN"; application.ErrorCode = "SUBMISSION_UNCERTAIN"; _applicationWorkflowStore.SaveApplication(application);
                            RevokeAutonomousApplyOnUncertain(application);
                            return Reply("NEEDS_HUMAN", new { applicationId, jobId = job.Id, state = application.State },
                                new { code = "SUBMISSION_UNCERTAIN", message = "没有读取到明确的智联成功回执；请核对投递记录，禁止自动重试。", retryable = false, recoveryActions = new[] { "browser.snapshot", "application.status" } }, "browser.snapshot", "application.status");
                        }

                        application.State = "SUBMITTED"; application.SubmittedAt = DateTimeOffset.UtcNow; application.Evidence = successText;
                        try { _applicationWorkflowStore.SaveApplication(application); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // 磁盘仍保留点击前的 SUBMITTING 记录，重启后也会阻止重复提交。
                            application.State = "SUBMITTED_UNRECORDED";
                            application.ErrorCode = "SUBMITTED_UNRECORDED";
                        }
                        var databaseRecorded = false;
                        try
                        {
                            await repository.AddAppliedJobsBatchAsync(new[] { CreateAppliedEntry(job, platformId, application.SubmittedAt!.Value) });
                            databaseRecorded = true;
                        }
                        catch { AppendLog("智联回执已确认，本次同步到 WPF 投递数据库失败；下次搜索将尝试补写。"); }
                        // 回执持久化后直接返回结论，避免页面快照耗时或失败影响成功响应。
                        return Reply("SUCCESS", new
                        {
                            applicationId, jobId = job.Id, state = application.State, duplicate = false,
                            jobTitle = job.Title, company = job.CompanyName, url = job.Url,
                            submittedAt = application.SubmittedAt, evidence = successText, databaseRecorded
                        }, null, "application.status", "jobs.detail");
                    }

                    case "browser.close":
                    {
                        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("confirmClose", out var confirm) || confirm.ValueKind != JsonValueKind.True)
                            return Fail("CONFIRMATION_REQUIRED", "关闭 WPF 浏览器需要 confirmClose=true。");
                        PlaywrightUtil.Close();
                        return Reply("SUCCESS", new { sessionId = _controlSessionId, browserReady = false }, null, "browser.open", "auth.login.start");
                    }

                    case "auth.status":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant();
                        if (!TryResolvePlatform(sourceId, out var platform)) return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        // 本地会话可尝试恢复，已登录状态仍需当前平台页面的证据。
                        var hasSavedSession = PlaywrightUtil.IsCookieValid(platform.CookiePath);
                        var page = TryGetCurrentBrowserPage();
                        if (page == null) return Reply("NEEDS_HUMAN", new { sourceId, authState = "BROWSER_NOT_READY", hasSavedSession, checkedAt = DateTimeOffset.Now },
                            new { code = "BROWSER_NOT_READY", message = "当前 WPF 进程没有可检查的浏览器页面；这不代表账号未登录。请先用 browser.window.status 检查当前 WPF 浏览器状态。", retryable = true, recoveryActions = new[] { "browser.open", "auth.login.start" } },
                            "browser.window.status", "browser.open", "auth.login.start");
                        var state = await GetAuthStateAsync(page, platform);
                        return Reply("SUCCESS", new { sourceId, authState = state, hasSavedSession, checkedAt = DateTimeOffset.Now, pageUrl = SafePageUrl(page.Url) }, null,
                            state == "AUTHENTICATED" ? new[] { "jobs.search", "jobs.detail", "application.decide", "application.prepare", "application.status", "browser.snapshot" } : new[] { "auth.login.start", "browser.snapshot" });
                    }

                    case "auth.login.start":
                    {
                        var sourceId = ReadString(arguments, "sourceId")?.ToLowerInvariant();
                        if (!TryResolvePlatform(sourceId, out var platform)) return Fail("UNSUPPORTED_SOURCE", "sourceId 仅支持 boss、zhilian、job51。");
                        // 优先复用当前页面已验证的会话，避免把已登录用户带回登录页。
                        var currentPage = TryGetCurrentBrowserPage();
                        if (currentPage != null && await GetAuthStateAsync(currentPage, platform) == "AUTHENTICATED")
                            return Authenticated(currentPage, "active");

                        // 重启后由 WPF 自行还原保存的会话，再访问平台核验，CLI 只收到验证结果。
                        if (PlaywrightUtil.IsCookieValid(platform.CookiePath))
                        {
                            controlStage = "auth.restore_saved_session";
                            await PlaywrightUtil.InitAsync();
                            var restorePage = PlaywrightUtil.GetPageObject();
                            await PlaywrightUtil.LoadCookies(platform.CookiePath);
                            await restorePage.GotoAsync(platform.HomeUrl, new()
                            {
                                WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded,
                                Timeout = 15000
                            });
                            var deadline = System.Diagnostics.Stopwatch.StartNew();
                            do
                            {
                                if (await GetAuthStateAsync(restorePage, platform) == "AUTHENTICATED")
                                {
                                    await PlaywrightUtil.SaveCookies(platform.CookiePath, restorePage, platform.Host);
                                    return Authenticated(restorePage, "restored");
                                }
                                await Task.Delay(250);
                            } while (deadline.Elapsed < TimeSpan.FromSeconds(3));
                        }

                        controlStage = "auth.open_manual_login";
                        var loginPage = await PlaywrightUtil.OpenBrowserForLogin(platform.LoginUrl, platform.CookiePath, diagnosticLog: message =>
                            Dispatcher.BeginInvoke(() => AppendLog(message)), loadSavedCookies: false);
                        _ = Task.Run(async () =>
                        {
                            var authenticated = await PlaywrightUtil.WaitForLogin(loginPage, platform.CookiePath, platform.Host, platform.AuthSelector);
                            if (authenticated) Dispatcher.BeginInvoke(() => AppendLog($"{platform.DisplayName} 登录已通过页面标志确认，已保存该平台 Cookie。"));
                        });
                        return Reply("NEEDS_HUMAN", new { sessionId = _controlSessionId, sourceId, authState = "WAITING_USER", loginPageUrl = SafePageUrl(loginPage.Url) },
                            new { code = "USER_ACTION_REQUIRED", message = "请在 WPF 打开的浏览器中完成登录；CLI 不接收账号密码或验证码。", retryable = false, recoveryActions = new[] { "auth.status", "browser.snapshot" } },
                            "auth.status", "browser.snapshot", "browser.close");

                        object Authenticated(Microsoft.Playwright.IPage page, string sessionSource) =>
                            Reply("SUCCESS", new { sessionId = _controlSessionId, sourceId, authState = "AUTHENTICATED", sessionSource, pageUrl = SafePageUrl(page.Url) }, null,
                                "auth.status", "browser.snapshot", "jobs.search", "jobs.detail", "application.status");
                    }

                    default:
                        return Fail("UNKNOWN_OPERATION", "未知 operation；请先查询 capabilities。");
                }
            }
            catch (Exception ex)
            {
                var exceptionType = ex.GetType().Name;
                AppendLog($"CLI operation {operation} failed at {controlStage} ({exceptionType}); exception details suppressed.");
                return Reply("FAILED", null,
                    new { code = "OPERATION_FAILED", message = "控制操作失败；请在 WPF 查看脱敏日志。", exceptionType, stage = controlStage, retryable = true, recoveryActions = Array.Empty<string>() });
            }
        }

        private static string CanonicalJobUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/') : "";

        private async Task<List<AppliedJobEntry>> LoadZhilianHistoryAsync(SQLiteRepository repository, long platformId)
        {
            var history = await repository.GetAppliedJobsAsync(platformId);
            var urls = history.Select(entry => CanonicalJobUrl(entry.JobUrl)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = _applicationWorkflowStore.GetConfirmedSubmissions("zhilian")
                .Where(entry => CanonicalJobUrl(entry.Job.Url) is { Length: > 0 } url && urls.Add(url))
                .Select(entry => CreateAppliedEntry(entry.Job, platformId, entry.SubmittedAt)).ToArray();
            // 只补写已确认的缺失回执，按数据库唯一键去重并保留原始投递时间。
            if (missing.Length != 0)
            {
                await repository.AddAppliedJobsBatchAsync(missing);
                history.AddRange(missing);
            }
            return history;
        }

        private async Task SyncConfirmedCliHistoryOnStartupAsync()
        {
            var repository = _dataManager?.GetRepository();
            if (repository == null || _applicationWorkflowStore.GetConfirmedSubmissions("zhilian").Count == 0) return;
            try
            {
                await LoadZhilianHistoryAsync(repository, await repository.GetOrCreatePlatformIdAsync("智联招聘"));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "补写已确认的 CLI 智联投递记录失败");
            }
        }

        private static async Task<bool> IsAlreadyAppliedAsync(SQLiteRepository repository, long platformId, StoredJob job)
        {
            var url = CanonicalJobUrl(job.Url);
            var company = NormalizeCompany(job.CompanyName, job.Location);
            var history = await repository.GetAppliedJobsAsync(platformId);
            return history.Any(entry =>
                (url.Length > 0 && string.Equals(url, CanonicalJobUrl(entry.JobUrl), StringComparison.OrdinalIgnoreCase)) ||
                (company.Length > 0 && string.Equals(company, NormalizeCompany(entry.CompanyName, entry.Location), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(job.Title, entry.JobName, StringComparison.OrdinalIgnoreCase)));
        }

        private static string NormalizeCompany(string company, string? location)
        {
            var name = string.Join(' ', company.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var area = string.Join(' ', (location ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return area.Length > 0 && name.EndsWith(" " + area, StringComparison.Ordinal)
                ? name[..^(area.Length + 1)] : name;
        }

        private static AppliedJobEntry CreateAppliedEntry(StoredJob job, long platformId, DateTimeOffset submittedAt) => new()
        {
            PlatformId = platformId, CompanyName = NormalizeCompany(job.CompanyName, job.Location),
            JobName = job.Title, JobUrl = job.Url, Salary = job.Salary, Location = job.Location,
            RecruiterName = "智联招聘 CLI 投递", AppliedAt = submittedAt.LocalDateTime
        };

        private static void BringApprovalToFront(Window review)
        {
            // 提醒用户一次，结束后恢复窗口原来的置顶属性。
            if (review.WindowState == WindowState.Minimized) review.WindowState = WindowState.Normal;
            var wasTopmost = review.Topmost;
            review.Topmost = true;
            review.Activate();
            review.Topmost = wasTopmost;
        }

        private static IJobPlatformBrowserOperations? ResolveBrowserOperations(string? sourceId) => sourceId switch
        {
            "boss" => BossService.Browser,
            "zhilian" => ZhilianService.Browser,
            "job51" => Job51Service.Browser,
            _ => null
        };

        private static PlatformBrowserSite? ResolvePlatform(string? sourceId) =>
            ResolveBrowserOperations(sourceId)?.Site;

        private static bool TryResolvePlatform(string? sourceId, out PlatformBrowserSite platform)
        {
            platform = ResolvePlatform(sourceId)!;
            return platform != null;
        }

        private static bool IsPlatformHost(string expectedHost, string actualHost) =>
            actualHost.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) ||
            actualHost.EndsWith("." + expectedHost, StringComparison.OrdinalIgnoreCase);

        private static string GetSourceId(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.EndsWith("zhipin.com", StringComparison.OrdinalIgnoreCase) ? "boss" :
            Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Host.EndsWith("zhaopin.com", StringComparison.OrdinalIgnoreCase) ? "zhilian" :
            Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Host.EndsWith("51job.com", StringComparison.OrdinalIgnoreCase) ? "job51" : "unknown";

        private static string? SafePageUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Path) : url;

        private static Microsoft.Playwright.IPage? TryGetCurrentBrowserPage()
        {
            try { return PlaywrightUtil.IsReady ? PlaywrightUtil.GetPageObject() : null; }
            catch { return null; }
        }

        private static async Task<object> GetBrowserWindowStatus()
        {
            var runtime = PlaywrightUtil.GetRuntimeStatus();
            var page = TryGetCurrentBrowserPage();
            string? title = null;
            string? url = runtime.CurrentPageUrl;
            if (page != null)
            {
                url = page.Url;
                try { title = await page.TitleAsync(); } catch { }
            }
            return new
            {
                ownershipScope = "current_wpf_runtime",
                controllerInitialized = runtime.ControllerInitialized,
                playwrightConnected = runtime.BrowserProcessConnected,
                browserProcessRunning = runtime.BrowserProcessConnected || runtime.OwnedBrowserProcessCount > 0,
                windowOpen = runtime.OwnedBrowserWindowCount > 0 || (runtime.BrowserProcessConnected && runtime.PageCount > 0),
                ownedChromiumProcessCount = runtime.OwnedBrowserProcessCount,
                visibleWindowCount = runtime.OwnedBrowserWindowCount,
                pageOpen = runtime.PageCount > 0,
                pageCount = runtime.PageCount,
                browserReady = page != null,
                url = url == null ? null : SafePageUrl(url),
                title,
                sourceId = url == null ? null : GetSourceId(url),
                checkedAt = DateTimeOffset.Now
            };
        }

        private static Task<string> GetAuthStateAsync(Microsoft.Playwright.IPage page, PlatformBrowserSite platform) =>
            ReferenceEquals(page, TryGetCurrentBrowserPage()) &&
            ResolveBrowserOperations(GetSourceId(platform.HomeUrl)) is { } operations
                ? operations.GetAuthStatusAsync() : Task.FromResult("UNKNOWN");

        /// <summary>只解析用户选中的卡片，通过当前列表和详情面板核对后才分配岗位 ID。</summary>
        private async Task<StoredJob?> ResolveSearchCardAsync(SearchCardReference reference, CancellationToken cancellationToken)
        {
            var page = TryGetCurrentBrowserPage();
            if (page == null || !ReferenceEquals(page, reference.Page) || page.Url != reference.PageUrl)
                return null;

            var card = page.Locator(reference.CardSelector).Nth(reference.Index);
            var expectedText = reference.Card.GetProperty("text").GetString();
            var title = reference.Card.GetProperty("title").GetString();
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(expectedText))
                return null;

            try
            {
                var sameCard = await card.EvaluateAsync<bool>("""
                    (element, expected) => (element.innerText || element.textContent || '')
                      .replace(/\s+/g, ' ').trim().slice(0, 1200) === expected
                    """, expectedText, new() { Timeout = 2000 });
                if (!sameCard) return null;

                var previousUrl = await GetSelectedZhilianJobUrlAsync(page);
                // 同名卡片存在时，右侧标题一致不足以证明当前选中的是这张卡片。
                var titleMatches = page.Locator(reference.CardSelector).GetByText(title, new() { Exact = true });
                var alreadySelected = await titleMatches.CountAsync() == 1 &&
                    await HasZhilianSelectedTitleAsync(page, title) && !string.IsNullOrWhiteSpace(previousUrl);
                if (!alreadySelected)
                    await card.GetByText(title, new() { Exact = true }).ClickAsync(new() { Timeout = 2500 });

                for (var attempt = 0; attempt < 10; attempt++)
                {
                    var url = await GetSelectedZhilianJobUrlAsync(page);
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
                        IsZhilianJobDetailUrl(uri) && (alreadySelected || !SameZhilianJobUrl(previousUrl, url)) &&
                        await HasZhilianSelectedTitleAsync(page, title))
                    {
                        var saved = _applicationWorkflowStore.UpsertJob("zhilian", url, title, expectedText);
                        saved.Salary = reference.Card.GetProperty("salary").GetString() ?? "";
                        saved.Location = reference.Card.GetProperty("location").GetString() ?? "";
                        saved.CompanyName = NormalizeCompany(reference.Card.GetProperty("company").GetString() ?? "", saved.Location);
                        // 已核对右侧面板的身份，保留这份描述供独立详情页回源失败时使用。
                        var description = page.Locator(".job-description__content:visible");
                        if (await description.CountAsync() == 1 &&
                            (await description.InnerTextAsync(new() { Timeout = 800 })).Trim() is { Length: > 0 } body)
                            saved.Description = body;
                        _applicationWorkflowStore.SaveJob(saved);
                        return saved;
                    }
                    await Task.Delay(250, cancellationToken);
                }
            }
            catch (Microsoft.Playwright.PlaywrightException)
            {
                // 列表已刷新或卡片不可操作时，不把引用指向另一个岗位。
            }
            catch (TimeoutException)
            {
                // 单个引用解析超时由调用方重新搜索。
            }
            return null;
        }

        /// <summary>根据当前页面选择智联投递入口，并验证目标岗位。</summary>
        /// <summary>仅关闭已识别的智联消息入口图片导览。</summary>
        private static async Task<bool> TryDismissZhilianMessageGuideAsync(Microsoft.Playwright.ILocator guideMask)
        {
            if (await guideMask.CountAsync() != 1)
                return false;

            var guide = guideMask.Locator("xpath=..");
            if (await guide.Locator("img.im-message-entry-guide__img:visible").CountAsync() != 1)
                return false;

            try
            {
                // 该导览只有图片和背景遮罩。点遮罩左上角，避开图片和底层的操作按钮。
                await guideMask.ClickAsync(new() { Position = new() { X = 12, Y = 12 }, Timeout = 1500 });
                await guideMask.First.WaitForAsync(new() { State = Microsoft.Playwright.WaitForSelectorState.Hidden, Timeout = 2000 });
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
            catch (Microsoft.Playwright.PlaywrightException)
            {
                return false;
            }
        }

        // 仅使用列表外可见的详情标题，避免把左侧卡片本身误认成已更新的面板。
        private static async Task<bool> HasZhilianSelectedTitleAsync(Microsoft.Playwright.IPage page, string expectedTitle) =>
            await page.EvaluateAsync<bool>("""
                expected => {
                  const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                  const titles = document.querySelectorAll('.job-detail-summary__title-text, .job-detail-summary__title, h1.summary-plane__title, h3.summary-plane__title');
                  return Array.from(titles).some(node => node.getClientRects().length > 0 && norm(node.innerText) === norm(expected));
                }
                """, expectedTitle);

        private static async Task<string> GetSelectedZhilianJobUrlAsync(Microsoft.Playwright.IPage page) =>
            await page.EvaluateAsync<string>("""
                () => {
                  const detail=document.querySelector('.job-description__content');
                  const roots=[detail, detail?.parentElement, document];
                  for(const root of roots) {
                    if(!root)continue;
                    const anchors=Array.from(root.querySelectorAll("a[href*='/jobdetail/'],a[href*='/job_detail/']"));
                    for(const anchor of anchors) {
                      try {
                        const url=new URL(anchor.getAttribute('href'),location.href);
                        if(/(^|\.)zhaopin\.com$/i.test(url.hostname)&&/(^|\/)(jobdetail|job_detail)\//i.test(url.pathname))return url.href;
                      } catch {}
                    }
                  }
                  return '';
                }
                """);

        private static bool SameZhilianJobUrl(string? left, string? right)
        {
            if (!Uri.TryCreate(left, UriKind.Absolute, out var leftUri) || !Uri.TryCreate(right, UriKind.Absolute, out var rightUri))
                return false;
            return leftUri.Host.Equals(rightUri.Host, StringComparison.OrdinalIgnoreCase) &&
                   leftUri.AbsolutePath.Equals(rightUri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<bool> ClickUniqueVisibleTextAsync(Microsoft.Playwright.IPage page, string text)
        {
            var matches = page.GetByText(text, new Microsoft.Playwright.PageGetByTextOptions { Exact = true });
            var visible = new List<Microsoft.Playwright.ILocator>();
            var count = await matches.CountAsync();
            for (var i = 0; i < count; i++)
            {
                var item = matches.Nth(i);
                if (await item.IsVisibleAsync()) visible.Add(item);
            }
            if (visible.Count != 1) return false;
            await visible[0].ClickAsync(new Microsoft.Playwright.LocatorClickOptions { Force = true });
            return true;
        }

        private static bool IsZhilianJobDetailUrl(Uri uri) =>
            IsPlatformHost("zhaopin.com", uri.Host) &&
            System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath, @"(?:^|/)(?:jobdetail|job_detail)/",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);



        /// <summary>
        /// 需要重写
        /// </summary>
        /// <param name="page"></param>
        /// <returns></returns>
        private static async Task<object> SnapshotControlPageAsync(Microsoft.Playwright.IPage page)
        {
            var bodyText = await page.Locator("body").EvaluateAsync<string>(
                "e=>{const c=e.cloneNode(true);c.querySelectorAll('input,textarea,select,script,style,[contenteditable=true]').forEach(n=>n.remove());return c.innerText||c.textContent||''}");
            var text = bodyText.Length > 16000 ? bodyText[..16000] : bodyText;
            var fields = await page.Locator("input,textarea,select,[contenteditable=true]").EvaluateAllAsync<JsonElement>(
                "els=>els.map(e=>({tag:e.tagName,type:e.type||'',name:e.name||'',id:e.id||'',placeholder:e.getAttribute('placeholder')||'',required:e.required||false}))");
            var safeFields = fields.EnumerateArray().Where(field => field.GetProperty("type").GetString() is not ("password" or "hidden")).ToArray();
            var jobLinks = await page.EvaluateAsync<JsonElement>("""
                () => Array.from(document.querySelectorAll("a[href*='/jobdetail/'],a[href*='/job_detail/']"))
                  .map(a => ({ url: new URL(a.getAttribute('href'), location.href).href,
                    title: (a.innerText || a.textContent || '').replace(/\s+/g, ' ').trim() }))
                  .filter(x => x.title && x.title.length <= 160)
                  .slice(0, 20)
                """);
            var jobCards = await page.EvaluateAsync<JsonElement>("""
                () => Array.from(document.querySelectorAll('.job-list-panel .job-card')).slice(0, 30).map((card, index) => {
                  const norm = value => (value || '').replace(/\s+/g, ' ').trim();
                  const title = card.querySelector('.job-card__title,[class*="job-title"],[class*="position-name"],h1,h2,h3');
                  const anchor = card.querySelector("a[href*='/jobdetail/'],a[href*='/job_detail/']");
                  return { index, title: norm(title?.innerText || title?.textContent) || norm((card.innerText || '').split('\n')[0]),
                    text: norm(card.innerText || card.textContent).slice(0, 1200),
                    url: anchor?.href || card.getAttribute('data-url') || card.getAttribute('data-href') || '' };
                }).filter(card => card.title)
                """);
            var selectedJobDescription = await page.EvaluateAsync<string>("""
                () => (document.querySelector('.job-description__content')?.innerText || '').trim().slice(0, 10000)
                """);
            return new { url = SafePageUrl(page.Url), title = await page.TitleAsync(), text, truncated = bodyText.Length > text.Length, fields = safeFields, jobLinks, jobCards, selectedJobDescription };
        }
    }
}
