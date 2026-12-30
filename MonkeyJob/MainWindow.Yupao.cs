using System.IO;
using System.Text.Json;
using MonkeyJob.Control;
using JobsManage.Control;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;

namespace MonkeyJob;

public partial class MainWindow
{
    private readonly ChromeBridge _chromeBridge = new();

    // 鱼泡和 BOSS 直聘都通过 Chrome 扩展执行页面动作，审核链路共用这套平台描述。
    private sealed record ChromePlatform(string SourceId, string DisplayName, string Label, string HomeUrl,
        string RulesFile, string JobUrlPattern, string ErrorCodePrefix, string ChatEntry, string GreetingNote,
        string[] Receipts);

    private static readonly ChromePlatform YupaoChrome = new("yupao", "鱼泡直聘", "鱼泡", "https://www.yupao.com/",
        "yupao.json", @"^https://www\.yupao\.com/zhaogong/\d+/[\w-]+\.html$", "YUPAO", "免费聊",
        "鱼泡可能先发出默认消息，发现已有消息时会暂停。", ["已读", "送达"]);

    private static readonly ChromePlatform BossChrome = new("boss", "BOSS直聘", "BOSS直聘", "https://www.zhipin.com/",
        "boss.json", @"^https://www\.zhipin\.com/job_detail/[^/]+\.html$", "BOSS", "立即沟通",
        "进入会话后会核对职位卡片，发现已有相同内容时会暂停。", ["已发送"]);

    private static ChromePlatform? ResolveChromePlatform(string? sourceId) =>
        sourceId == "yupao" ? YupaoChrome : sourceId == "boss" ? BossChrome : null;

    private async void YupaoCompare_Click(object sender, RoutedEventArgs e)
    {
        await RunWorkbenchActionAsync(async () =>
        {
            if (ResolveChromePlatform(SelectedWorkbenchPlatform?.SourceId) is not { } platform) return;
            var jobs = workbenchJobs.Items.OfType<WorkbenchJob>().Where(j => j.SourceId == platform.SourceId).ToArray();
            var repository = _dataManager?.GetRepository();
            if (repository == null || _resumeProfileAIService == null ||
                string.IsNullOrWhiteSpace(await _resumeProfileAIService.GetCurrentResumeProfileAsync()))
            {
                workbenchNotice.Text = "请先保存简历画像并检查模型和本地数据库。";
                return;
            }
            var platformId = await repository.GetOrCreatePlatformIdAsync(platform.DisplayName);
            var matches = new List<WorkbenchJob>();
            var unverified = 0;
            for (var i = 0; i < jobs.Length; i++)
            {
                var job = jobs[i];
                var stored = _applicationWorkflowStore.GetJob(job.JobId);
                if (stored == null || stored.Decision == "skip" ||
                    _applicationWorkflowStore.IsRecordedSubmitted(job.JobId, "send_greeting") ||
                    _applicationWorkflowStore.FindActiveApplication(job.JobId) != null ||
                    await repository.IsJobInBlacklistAsync(platformId, stored.Url))
                {
                    job.MatchReason = "已跳过 · 请检查筛选决定、黑名单或沟通记录。";
                    continue;
                }
                workbenchNotice.Text = $"正在核对第 {i + 1}/{jobs.Length} 份 JD · {job.Title}";
                if (!await ReadWorkbenchDetailAsync(job, temporary: true) || string.IsNullOrWhiteSpace(job.Company))
                {
                    job.MatchReason = "待核实 · 无法确认岗位或公司。";
                    unverified++;
                    if (!_chromeBridge.IsConnected(platform.SourceId)) return;
                    continue;
                }
                if (await repository.IsCompanyInBlacklistAsync(platformId, job.Company))
                {
                    job.MatchReason = "已跳过 · 公司在黑名单中。";
                    continue;
                }
                if (!await MatchWorkbenchJobAsync(job)) return;
                if (job.FitLevel.HasValue) matches.Add(job);
                else if (job.MatchStatus == "Matched")
                {
                    job.MatchReason = "待核实 · 缺少匹配等级。 " + job.MatchReason;
                    unverified++;
                }
                else if (job.MatchStatus == "NeedsReview") unverified++;
            }
            var summary = $"匹配 {matches.Count} 份，{unverified} 份未核实。";
            if (matches.Count == 0)
            {
                workbenchNotice.Text = summary + "请查看各岗位匹配理由。";
                return;
            }
            var highest = matches.Max(m => m.FitLevel);
            var best = matches.Where(j => j.FitLevel == highest).ToArray();
            if (best.Length > 1)
            {
                workbenchNotice.Text = summary + $"有 {best.Length} 份同级匹配，请选择岗位后填写招呼语。";
                return;
            }
            workbenchJobs.SelectedItem = best[0];
            workbenchJobs.ScrollIntoView(best[0]);
            await PrepareChromeFromWorkbenchAsync(platform, best[0], "send_greeting", summary);
        });
    }

    private async void YupaoGreeting_Click(object sender, RoutedEventArgs e)
    {
        if (workbenchJobs.SelectedItem is not WorkbenchJob job) return;
        if (ResolveChromePlatform(job.SourceId) is not { } platform) return;
        var active = _applicationWorkflowStore.FindActiveApplication(job.JobId);
        if (active is { Action: "send_greeting", State: "SUBMISSION_UNCERTAIN" } &&
            _applicationWorkflowStore.GetJob(job.JobId) is { } stored)
        {
            if (_applicationReviewWindows.TryGetValue(active.ApplicationId, out var review))
                BringApprovalToFront(review);
            else ShowChromeReview(platform, stored, active, active.Greeting ?? "", 0);
            return;
        }
        await RunWorkbenchActionAsync(() => PrepareChromeFromWorkbenchAsync(platform, job, "send_greeting"));
    }

    private async Task PrepareChromeFromWorkbenchAsync(ChromePlatform platform, WorkbenchJob job, string action, string summary = "")
    {
        workbenchNotice.Text = action == "send_greeting" ? "正在打开招呼语审核窗口…" : "正在准备简历发送…";
        var response = await WorkbenchRequestAsync("application.decide", new
        {
            jobId = job.JobId, decision = "apply", prepare = true, action,
            reason = job.MatchReason.Length > 0 ? job.MatchReason : "用户在工作台选择此岗位。"
        });
        workbenchNotice.Text = ReadText(response, "status") == "WAITING_CONFIRM"
            ? summary + $"请在{platform.Label}审核窗口核对并发送。" : ReadError(response);
    }

    private async Task<object> PrepareChromeApplicationAsync(ChromePlatform platform, StoredJob job, JsonElement args,
        string? requestId, CancellationToken token, bool fromWorkbench)
    {
        object Error(string code, string message) => new
        {
            schemaVersion = PipeProtocol.SchemaVersion, requestId, status = "NEEDS_HUMAN", data = (object?)null,
            error = new { code, message, retryable = false }, allowedActions = new[] { "application.status" }, timestamp = DateTimeOffset.Now
        };
        var action = ReadString(args, "action");
        if (action is not ("send_resume" or "send_greeting"))
            return Error("ACTION_REQUIRED", "请选择 send_resume 或 send_greeting。");
        if (job.Decision != "apply" || string.IsNullOrWhiteSpace(job.Description))
            return Error("DECISION_REQUIRED", "请先核对 JD 并选择投递。");
        if (_applicationWorkflowStore.IsRecordedSubmitted(job.Id, action))
            return Error("ALREADY_SUBMITTED", "已登记此动作，请勿重复发送。");
        if (_applicationWorkflowStore.FindActiveApplication(job.Id) is { } active)
            return Error("APPLICATION_IN_PROGRESS", $"请先处理该岗位的待确认申请 {active.ApplicationId}。");
        var repository = _dataManager?.GetRepository();
        if (repository == null) return Error("PERSISTENCE_UNAVAILABLE", "无法核对黑名单和投递记录。");
        var platformId = await repository.GetOrCreatePlatformIdAsync(platform.DisplayName);
        if (await repository.IsJobInBlacklistAsync(platformId, job.Url) ||
            (job.CompanyName.Length > 0 && await repository.IsCompanyInBlacklistAsync(platformId, job.CompanyName)))
            return Error("BLACKLISTED", "岗位或公司在黑名单中。");
        if (action == "send_resume" && await IsAlreadyAppliedAsync(repository, platformId, job))
            return Error("ALREADY_SUBMITTED", "数据库中已有简历投递记录。");
        if (!fromWorkbench && ValidateChromeGreeting(args) is { } error)
            return Error("INVALID_GREETING", error);
        var draft = action == "send_greeting" ? ReadString(args, "greeting")?.Trim() ?? "" : "";
        token.ThrowIfCancellationRequested();
        var application = new StoredApplication
        {
            ApplicationId = "app_" + Guid.NewGuid().ToString("N"), JobId = job.Id, SourceId = platform.SourceId,
            Action = action, State = "WAITING_CONFIRM", PreparedUrl = job.Url, PreparedSurface = "manual",
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15)
        };
        _applicationWorkflowStore.CreateApplication(application);
        await Dispatcher.InvokeAsync(() => ShowChromeReview(platform, job, application, draft, platformId));
        return new
        {
            schemaVersion = PipeProtocol.SchemaVersion, requestId, status = "WAITING_CONFIRM", error = (object?)null,
            data = new { applicationId = application.ApplicationId, jobId = job.Id, action, manual = true, state = application.State,
                draftReady = action == "send_greeting" && draft.Length > 0, draftError = "" },
            allowedActions = new[] { "application.status", "application.waitForDecision", "application.cancel" }, timestamp = DateTimeOffset.Now
        };
    }

    private static string? ValidateChromeGreeting(JsonElement args)
    {
        if (ReadString(args, "action") != "send_greeting") return null;
        var text = ReadString(args, "greeting")?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return "请通过 greeting 传入招呼语正文。";
        return text.Length > 300 || text.Contains('\n') || text.Contains('\r')
            ? "招呼语须为 300 字以内的单行文字。" : null;
    }

    private void ShowChromeReview(ChromePlatform platform, StoredJob job, StoredApplication app, string draft, long platformId)
    {
        var greeting = app.Action == "send_greeting";
        var window = new Window { Owner = this, Title = greeting ? $"{platform.Label} · 招呼语" : $"{platform.Label} · 发送简历",
            Width = 580, Height = 680, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var title = app.PreparedPageTitle.Length > 0 ? app.PreparedPageTitle : job.Title;
        var company = app.PreparedCompany.Length > 0 ? app.PreparedCompany : job.CompanyName;
        var description = job.Description;
        var panel = new StackPanel { Margin = new Thickness(20) };
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = $"{title}  {company}\n{job.Location}  {job.Salary}",
            TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
        var input = new TextBox { Text = draft, Height = 112, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false,
            Foreground = System.Windows.Media.Brushes.Black, Background = System.Windows.Media.Brushes.White,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8) };
        var draftStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
        if (greeting)
        {
            panel.Children.Add(new TextBlock { Text = "招呼语 · 请核对后发送", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) });
            panel.Children.Add(input);
            panel.Children.Add(draftStatus);
            draftStatus.Text = string.IsNullOrWhiteSpace(draft) ? "请填写招呼语后再确认发送。" : "";
        }
        panel.Children.Add(new TextBox { Text = job.Description, Height = 140, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 10) });
        if (greeting && !string.IsNullOrWhiteSpace(job.DecisionReason))
            panel.Children.Add(new TextBlock { Text = job.DecisionReason, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var hint = new TextBlock { Text = app.State == "SUBMISSION_UNCERTAIN" ? "上次发送结果待核实。请查看对应会话，确认已发送后登记。"
            : greeting ? $"请核对岗位、公司和招呼语。确认后将自动点击「{platform.ChatEntry}」并发送。{platform.GreetingNote}"
            : "请核对招聘方和简历类型。岗位页可能有「发送简历」，聊天页有「发简历」。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        panel.Children.Add(hint);
        var open = new Button { Content = greeting ? "手动处理：复制招呼语并打开岗位" : "确认简历发送意向，打开岗位", Margin = new Thickness(0, 0, 0, 6) };
        var fill = new Button { Content = "核对当前会话并填入招呼语", IsEnabled = false, Margin = new Thickness(0, 0, 0, 6) };
        var send = new Button { Content = "确认免费聊并发送给 HR", IsEnabled = false, Margin = new Thickness(0, 0, 0, 6), FontWeight = FontWeights.SemiBold };
        var inspect = new Button { Content = $"核对当前{platform.Label}页面的入口和回执", Margin = new Thickness(0, 0, 0, 6) };
        var confirm = new Button { Content = greeting ? "我已发送招呼语，登记结果" : "我已发送简历，登记结果", IsEnabled = false };
        if (greeting) panel.Children.Add(send);
        panel.Children.Add(open);
        if (greeting) panel.Children.Add(fill);
        panel.Children.Add(inspect);
        panel.Children.Add(confirm);
        string? receipt = null;
        JsonElement prepared = default;
        bool busy = false;
        void RefreshButtons()
        {
            var waiting = app.State == "WAITING_CONFIRM";
            var approved = waiting && app.ApprovedAt.HasValue;
            open.IsEnabled = !busy && waiting && (!greeting || !string.IsNullOrWhiteSpace(input.Text));
            fill.IsEnabled = !busy && approved && _chromeBridge.IsConnected(platform.SourceId);
            send.IsEnabled = !busy && waiting && !string.IsNullOrWhiteSpace(input.Text);
            send.Content = prepared.ValueKind == JsonValueKind.Object ? "确认发送给 HR" : $"确认{platform.ChatEntry}并发送给 HR";
            inspect.IsEnabled = !busy && (waiting || app.State == "SUBMISSION_UNCERTAIN");
            confirm.IsEnabled = !busy && (approved || app.State == "SUBMISSION_UNCERTAIN");
            input.IsReadOnly = busy || !waiting;
        }

        async Task<JsonElement> ExchangeAsync(string operation)
        {
            using var rules = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "BrowserSelectors", platform.RulesFile)));
            return await _chromeBridge.ExchangeAsync(platform.SourceId, new
            {
                operation, url = app.PreparedUrl, title, company, action = app.Action,
                description = operation == "autoGreeting" ? description : null,
                greeting = greeting ? input.Text.Trim() : null, rules = rules.RootElement,
                tabId = prepared.ValueKind == JsonValueKind.Object ? prepared.GetProperty("tabId").GetInt32() : (int?)null,
                documentId = ReadString(prepared, "documentId"), ticket = ReadString(prepared, "ticket")
            }, CancellationToken.None);
        }

        input.TextChanged += (_, _) =>
        {
            draftStatus.Text = string.IsNullOrWhiteSpace(input.Text) ? "请填写招呼语后再确认发送。" : "";
            prepared = default;
            receipt = null;
            app.ApprovedAt = null;
            RefreshButtons();
            hint.Text = $"招呼语已修改。请核对后重新确认，软件将点击「{platform.ChatEntry}」并发送。";
        };
        open.Click += async (_, _) =>
        {
            if (app.State != "WAITING_CONFIRM" || app.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                hint.Text = "审核已失效，请重新准备。";
                return;
            }
            busy = true;
            prepared = default;
            RefreshButtons();
            try
            {
                if (greeting)
                {
                    if (string.IsNullOrWhiteSpace(input.Text)) { hint.Text = "请先填写招呼语。"; return; }
                    if (input.Text.Trim().Length > 300) { hint.Text = "请将招呼语缩短至 300 字以内。"; return; }
                    Clipboard.SetText(input.Text.Trim());
                }
                if (greeting && _chromeBridge.IsConnected(platform.SourceId))
                {
                    var result = await ExchangeAsync("openGreeting");
                    if (app.State != "WAITING_CONFIRM") return;
                    if (!result.GetProperty("ok").GetBoolean())
                    {
                        hint.Text = "请检查扩展版本和 Chrome 连接。";
                        return;
                    }
                }
                else Process.Start(new ProcessStartInfo(job.Url) { UseShellExecute = true });
                receipt = null;
                app.ApprovedAt = DateTimeOffset.UtcNow;
                hint.Text = greeting ? $"已复制招呼语。请核对岗位，确认后进入「{platform.ChatEntry}」，再核对会话并填入。"
                    : $"请在{platform.Label}核对简历类型并手动发送，发送后可核对回执。";
            }
            catch (Exception ex) { hint.Text = ex.Message; }
            finally { busy = false; RefreshButtons(); }
        };
        fill.Click += async (_, _) =>
        {
            prepared = default;
            busy = true;
            RefreshButtons();
            try
            {
                var result = await ExchangeAsync("fillGreeting");
                if (app.State != "WAITING_CONFIRM") return;
                if (!result.GetProperty("ok").GetBoolean() || string.IsNullOrEmpty(ReadString(result, "ticket")) ||
                    string.IsNullOrEmpty(ReadString(result, "documentId")) || !result.TryGetProperty("tabId", out _))
                {
                    hint.Text = ReadString(result, "message") ?? $"无法核对会话，请在{platform.Label}手动操作。";
                    return;
                }
                prepared = result;
                hint.Text = "已填入聊天框。请核对 HR、岗位和完整消息，再确认发送。";
            }
            catch (Exception) { hint.Text = "未能核对聊天框，请检查 Chrome 连接及页面内容。"; }
            finally { busy = false; RefreshButtons(); }
        };
        send.Click += async (_, _) =>
        {
            if (app.State != "WAITING_CONFIRM" || busy) return;
            if (app.ExpiresAt <= DateTimeOffset.UtcNow) { hint.Text = "审核已过期，请重新准备。"; return; }
            if (!_chromeBridge.IsConnected(platform.SourceId)) { hint.Text = $"请在{platform.Label}页面点击 Chrome 扩展图标，连接后再确认。"; return; }
            var text = input.Text.Trim();
            if (text.Length is 0 or > 300 || text.Contains('\n') || text.Contains('\r') || string.IsNullOrWhiteSpace(company))
            {
                hint.Text = "请核实公司，并填写 300 字以内的单行招呼语。";
                return;
            }
            var automatic = prepared.ValueKind != JsonValueKind.Object;
            busy = true;
            RefreshButtons();
            try
            {
                var repository = _dataManager!.GetRepository();
                if (await repository.IsJobInBlacklistAsync(platformId, app.PreparedUrl) ||
                    await repository.IsCompanyInBlacklistAsync(platformId, company) ||
                    _applicationWorkflowStore.IsRecordedSubmitted(job.Id, app.Action) ||
                    job.Title != title || job.CompanyName != company || job.Description != description ||
                    job.Decision != "apply" || app.State != "WAITING_CONFIRM" || app.ExpiresAt <= DateTimeOffset.UtcNow)
                {
                    hint.Text = "岗位、审核状态或黑名单已变化，请重新核对。";
                    return;
                }
                app.ApprovedAt = DateTimeOffset.UtcNow;
                app.Greeting = text;
                app.PreparedPageTitle = title;
                app.PreparedCompany = company;
                app.State = "SUBMITTING";
                _applicationWorkflowStore.SaveApplication(app);
                hint.Text = automatic ? $"正在核对岗位、进入{platform.ChatEntry}并发送招呼语…" : "正在发送并核对回执…";
                var result = await ExchangeAsync(automatic ? "autoGreeting" : "sendGreeting");
                var status = ReadString(result, "receipt");
                if (result.GetProperty("ok").GetBoolean() && status != null && platform.Receipts.Contains(status))
                {
                    app.SubmittedAt = DateTimeOffset.UtcNow;
                    app.Evidence = $"{platform.Label}会话中本次招呼语显示「{status}」";
                    app.State = "SUBMITTED";
                    try { _applicationWorkflowStore.SaveApplication(app); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        app.State = "SUBMITTING";
                        app.SubmittedAt = null;
                        app.Evidence = null;
                        throw;
                    }
                    workbenchNotice.Text = app.Evidence;
                    window.Close();
                    return;
                }
                if (result.TryGetProperty("blocked", out var blocked) && blocked.ValueKind == JsonValueKind.True)
                {
                    app.State = "WAITING_CONFIRM";
                    app.Greeting = null;
                    app.ApprovedAt = null;
                    hint.Text = ReadString(result, "message") ?? "发送前核对失败，请重新确认。";
                    try { _applicationWorkflowStore.SaveApplication(app); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        hint.Text += " 本地记录写入失败。";
                    }
                    return;
                }
                hint.Text = ReadString(result, "message") ?? "未取得明确回执。";
            }
            catch (Exception)
            {
                hint.Text = $"发送流程中断，请检查{platform.Label}会话。";
            }
            finally
            {
                prepared = default;
                busy = false;
                if (app.State == "SUBMITTING")
                {
                    app.State = "SUBMISSION_UNCERTAIN";
                    app.ErrorCode = "SUBMISSION_UNCERTAIN";
                    hint.Text += " 请人工核对结果，避免重复发送。";
                    try { _applicationWorkflowStore.SaveApplication(app); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        hint.Text += " 本地记录写入失败。";
                    }
                }
                RefreshButtons();
            }
        };
        inspect.Click += async (_, _) =>
        {
            receipt = null;
            if (!_chromeBridge.IsConnected(platform.SourceId))
            {
                hint.Text = $"请在普通 Chrome 的{platform.Label}页面点击扩展图标，连接后再核对。";
                return;
            }
            busy = true;
            RefreshButtons();
            hint.Text = "正在核对当前页面…";
            try
            {
                var result = await ExchangeAsync("inspect");
                if (app.State is not ("WAITING_CONFIRM" or "SUBMISSION_UNCERTAIN")) return;
                if (!result.GetProperty("ok").GetBoolean())
                {
                    hint.Text = ReadString(result, "message") ?? "页面无法核对。";
                    return;
                }
                var labels = result.GetProperty("actions").EnumerateArray().Select(x => x.GetString());
                var entries = string.Join("、", labels);
                var status = ReadString(result, "receipt");
                if (greeting && status != null && platform.Receipts.Contains(status))
                    receipt = $"会话中同文消息显示「{status}」";
                hint.Text = $"当前入口：{(entries.Length == 0 ? "未识别" : entries)}。";
                hint.Text += receipt != null ? $"{receipt}。请确认是否为本次发送。"
                    : platform.SourceId == "yupao" && !greeting && status == "你的附件简历已经发送给老板"
                        ? "发现历史附件简历记录，请另行核实本次发送的简历类型和结果。"
                        : "未核实本次发送结果，请在对应会话中确认后再登记。";
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                hint.Text = "无法核对页面，请检查 Chrome 连接和扩展版本。";
            }
            finally
            {
                busy = false;
                RefreshButtons();
            }
        };
        confirm.Click += async (_, _) =>
        {
            if (app.State is not ("WAITING_CONFIRM" or "SUBMISSION_UNCERTAIN") || !app.ApprovedAt.HasValue ||
                (greeting && string.IsNullOrWhiteSpace(input.Text))) return;
            if (app.State == "WAITING_CONFIRM" && app.ExpiresAt <= DateTimeOffset.UtcNow) { hint.Text = "审核已过期，请重新准备。"; return; }
            var previousState = app.State;
            busy = true;
            RefreshButtons();
            app.Greeting = greeting ? input.Text.Trim() : null;
            app.State = "SUBMITTED";
            app.ErrorCode = null;
            app.SubmittedAt = DateTimeOffset.UtcNow;
            app.Evidence = greeting ? "用户确认已发送招呼语" : "用户确认已发送简历";
            if (receipt != null) app.Evidence += $"，{receipt}";
            try { _applicationWorkflowStore.SaveApplication(app); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                app.State = previousState;
                if (previousState == "SUBMISSION_UNCERTAIN") app.ErrorCode = previousState;
                app.SubmittedAt = null;
                app.Evidence = null;
                busy = false;
                RefreshButtons();
                hint.Text = "记录写入失败，请检查本地文件后重新登记。";
                return;
            }
            if (!greeting)
            {
                try { await _dataManager!.GetRepository().AddAppliedJobsBatchAsync(new[] { CreateAppliedEntry(job, platformId, app.SubmittedAt.Value) }); }
                catch (Exception) { AppendLog($"{platform.Label}简历记录已保存，数据库同步失败。"); }
            }
            workbenchNotice.Text = app.Evidence;
            window.Close();
        };
        _applicationReviewWindows[app.ApplicationId] = window;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _approvalNotifications[app.ApplicationId] = completion;
        window.Closing += (_, e) => e.Cancel = app.State == "SUBMITTING";
        window.Closed += (_, _) =>
        {
            _applicationReviewWindows.Remove(app.ApplicationId);
            _approvalNotifications.Remove(app.ApplicationId);
            if (app.State == "WAITING_CONFIRM")
            {
                app.State = "CANCELLED";
                _applicationWorkflowStore.SaveApplication(app);
            }
            completion.TrySetResult();
            RefreshWorkbenchApproval();
        };
        RefreshButtons();
        window.Show();
        RefreshWorkbenchApproval();
    }

    private async Task<object> ReadChromeAsync(ChromePlatform platform, JsonElement args, StoredJob? job,
        string? requestId, CancellationToken token)
    {
        object Reply(string status, object? data, object? error, params string[] allowedActions) =>
            new { schemaVersion = PipeProtocol.SchemaVersion, requestId, operationId = (string?)null,
                status, data, error, allowedActions, timestamp = DateTimeOffset.Now };
        object Stop(string code, string message) => Reply("NEEDS_HUMAN", new { sourceId = platform.SourceId },
            new { code, message, retryable = false, recoveryActions = new[] { "auth.status" } }, "auth.status");

        var keyword = ReadString(args, "keyword")?.Trim();
        var city = ReadString(args, "city")?.Trim().TrimEnd('市');
        if (job == null && (string.IsNullOrEmpty(keyword) || keyword.Length > 80 ||
            args.TryGetProperty("location", out _) || args.TryGetProperty("keywords", out _)))
            return Stop("INVALID_ARGUMENT", "请提供单个 keyword，可选 city。");
        if (!_chromeBridge.IsConnected(platform.SourceId))
            return Stop("CHROME_DISCONNECTED", $"请在普通 Chrome 的{platform.Label}页面点击 AI Jobs Agent 扩展图标。");
        var limit = args.TryGetProperty("maxResults", out var max) && max.ValueKind == JsonValueKind.Number
            && max.TryGetInt32(out int n) ? Math.Clamp(n, 1, 30) : 12;
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "BrowserSelectors", platform.RulesFile)));
        JsonElement result;
        try
        {
            result = await _chromeBridge.ExchangeAsync(platform.SourceId, new { operation = job == null ? "search" : "detail",
                keyword, city, limit, url = job?.Url, rules = config.RootElement,
                temporary = job != null && args.TryGetProperty("temporary", out var temporary) && temporary.ValueKind == JsonValueKind.True }, token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
            return Stop("CHROME_DISCONNECTED", $"Chrome 连接中断或超时，请检查{platform.Label}页面后重新连接。");
        }
        if (!result.GetProperty("ok").GetBoolean())
            return Stop($"{platform.ErrorCodePrefix}_PAGE_UNVERIFIED", ReadString(result, "message") ?? $"请检查{platform.Label}页面。");
        if (job != null)
        {
            var description = ReadString(result, "description");
            if (string.IsNullOrWhiteSpace(description) || ReadString(result, "url") != job.Url ||
                ReadString(result, "title") != job.Title)
                return Stop("DETAIL_UNVERIFIED", "岗位标题、链接或 JD 无法核对。");
            job.Description = description;
            if (ReadString(result, "company") is { Length: > 0 } company && company != "公司") job.CompanyName = company;
            else if (job.CompanyName == "公司") job.CompanyName = "";
            if (ReadString(result, "location") is { Length: > 0 } location) job.Location = location;
            if (ReadString(result, "salary") is { Length: > 0 } salary) job.Salary = salary;
            _applicationWorkflowStore.SaveJob(job);
            return Reply("SUCCESS", new { sourceId = platform.SourceId, jobId = job.Id, title = job.Title, company = job.CompanyName,
                location = job.Location, salary = job.Salary, url = job.Url, description, descriptionSource = "fetched",
                actions = result.TryGetProperty("actions", out var actions) ? actions : default(JsonElement?),
                canPrepareApplication = true }, null, "jobs.match", "application.decide");
        }
        var jobs = new List<object>();
        var terms = Regex.Matches(keyword!, @"[a-zA-Z0-9]+|应用|开发|工程师|[\u4e00-\u9fa5]").Select(m => m.Value).ToArray();
        foreach (var row in result.GetProperty("jobs").EnumerateArray().Take(limit))
        {
            var url = ReadString(row, "url");
            var title = ReadString(row, "title");
            if (string.IsNullOrWhiteSpace(title) || url == null || !Regex.IsMatch(url, platform.JobUrlPattern)) continue;
            if (terms.Any(term => !title.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
            if (!string.IsNullOrEmpty(city) && !(ReadString(row, "location") ?? "").Contains(city, StringComparison.Ordinal)) continue;
            var saved = _applicationWorkflowStore.UpsertJob(platform.SourceId, url, title, keyword!);
            if (ReadString(row, "company") is { Length: > 0 } company) saved.CompanyName = company;
            if (ReadString(row, "location") is { Length: > 0 } location) saved.Location = location;
            if (ReadString(row, "salary") is { Length: > 0 } salary) saved.Salary = salary;
            _applicationWorkflowStore.SaveJob(saved);
            jobs.Add(new { sourceId = platform.SourceId, jobId = saved.Id, title, url, company = saved.CompanyName,
                location = saved.Location, salary = saved.Salary, description = saved.Description });
        }
        if (jobs.Count == 0)
            return Stop("NO_MATCHING_TITLES", "当前列表没有匹配的职位标题，请缩短关键词或调整地区。");
        return Reply("SUCCESS", new { sourceId = platform.SourceId, keyword, city, jobs }, null, "jobs.detail", "jobs.search");
    }
}
