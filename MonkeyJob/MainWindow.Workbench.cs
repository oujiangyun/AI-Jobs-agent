using JobsManage.Control;
using JobsManage.Enums;
using JobsManage.Interfaces;
using JobsManage.Utils;
using Microsoft.Playwright;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MonkeyJob;

public partial class MainWindow
{
    private readonly SemaphoreSlim _controlRequestGate = new(1, 1);
    private bool _workbenchBusy;
    private string? _pendingWorkbenchLogin;
    private static readonly Brush LoginPendingBrush = new SolidColorBrush(Color.FromRgb(255, 241, 206));
    private static readonly Brush LoginConfirmedBrush = new SolidColorBrush(Color.FromRgb(227, 246, 236));
    private static readonly Brush LoginNeutralBrush = new SolidColorBrush(Color.FromRgb(232, 241, 235));
    private WorkbenchPlatform? SelectedWorkbenchPlatform => workbenchPlatform?.SelectedItem as WorkbenchPlatform;

    private sealed record WorkbenchPlatform(string SourceId, IJobPlatformBrowserOperations Browser)
    {
        public string Name => Browser.Site.DisplayName;
        public bool CanSearch => SourceId is "yupao" or "boss" || Browser is IJobPlatformSearchOperations or IJobPlatformSummaryOperations;
        public bool CanSetLocation => Browser is IJobPlatformLocationOperations;
        public string Label => CanSearch ? Name : $"{Name} · 仅登录";
    }

    private sealed class WorkbenchJob(JsonElement row)
    {
        public string Title { get; } = ReadText(row, "title");
        public string Company { get; set; } = ReadText(row, "company");
        public string Location { get; set; } = ReadText(row, "location");
        public string Salary { get; set; } = ReadText(row, "salary");
        public string SourceId { get; } = ReadText(row, "sourceId");
        public string Platform => ResolveBrowserOperations(SourceId)?.Site.DisplayName ?? SourceId;
        public string JobId { get; set; } = ReadText(row, "jobId");
        public string ResultRef { get; } = ReadText(row, "resultRef");
        public string CandidateUrl { get; } = ReadText(row, "candidateUrl");
        public string Description { get; set; } = ReadText(row, "description");
        public bool Applied { get; } = row.TryGetProperty("applied", out var applied) && applied.ValueKind == JsonValueKind.True;
        public string MatchReason { get; set; } = "";
        public string MatchStatus { get; set; } = "";
        public int? FitLevel { get; set; }
    }

    private void InitializeWorkbenchPlatforms()
    {
        workbenchPlatform.ItemsSource = BrowserPlatforms
            .OrderByDescending(entry => entry.Value is IJobPlatformSearchOperations)
            .Select(entry => new WorkbenchPlatform(entry.Key, entry.Value)).ToArray();
        workbenchPlatform.SelectedIndex = 0;
    }

    private async void WorkbenchPlatform_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedWorkbenchPlatform is not { } platform) return;
        workbenchLocation.Clear();
        RefreshWorkbenchSelection();
        workbenchLoginBanner.Visibility = Visibility.Collapsed;
        if (_pendingWorkbenchLogin is { } waitingSource)
            PublishWorkbenchLoginState(waitingSource, "WAITING_USER");
        workbenchNotice.Text = platform.CanSearch ? "" : $"{platform.Name}当前支持登录。";
        await RefreshWorkbenchAuthAsync();
    }

    // 本地按钮与外部 CLI 共用控制入口，防止并行切换同一张招聘页面。
    private async Task<object> RunControlRequestAsync(JsonElement request, CancellationToken cancellationToken, bool fromWorkbench = false)
    {
        await _controlRequestGate.WaitAsync(cancellationToken);
        try { return await HandleControlRequestAsync(request, cancellationToken, fromWorkbench); }
        finally { _controlRequestGate.Release(); }
    }

    private async Task<object> HandleCliRequestAsync(JsonElement request, CancellationToken cancellationToken)
    {
        Dispatcher.BeginInvoke(() => workbenchCli.Text = "CLI 已连接");
        var reply = await RunControlRequestAsync(request, cancellationToken);
        var operation = ReadText(request, "operation");
        if (operation is "auth.status" or "application.prepare" or "application.submit")
        {
            var payload = JsonSerializer.SerializeToElement(reply);
            var data = payload.GetProperty("data");
            var error = ReadText(payload.GetProperty("error"), "code");
            if (ReadText(data, "authState") is "NEEDS_LOGIN" or "AUTHENTICATED")
                PublishWorkbenchLoginState(ReadText(data, "sourceId"), ReadText(data, "authState"));
            else if (error is "LOGIN_REQUIRED" or "AUTH_NOT_CONFIRMED")
                PublishWorkbenchLoginState("zhilian", "NEEDS_LOGIN");
        }
        return reply;
    }

    // CLI 和界面共享登录结果，独立任务仍按自身选中的平台运行。
    private void PublishWorkbenchLoginState(string? sourceId, string state)
    {
        var browser = ResolveBrowserOperations(sourceId);
        if (browser == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            var name = browser.Site.DisplayName;
            var wasWaiting = _pendingWorkbenchLogin == sourceId;
            if (state == "WAITING_USER") _pendingWorkbenchLogin = sourceId;
            if ((state is "AUTHENTICATED" or "LOGIN_TIMEOUT" or "PAGE_CLOSED" or "LOGIN_FAILED") && wasWaiting)
                _pendingWorkbenchLogin = null;
            if (state == "AUTHENTICATED")
            {
                _viewModel.SetLoginStatus(true, $"{name}已登录");
                if (!_viewModel.IsRunning) _viewModel.IsStartEnabled = true;
            }
            var isSelected = SelectedWorkbenchPlatform?.SourceId == sourceId;
            if (isSelected) UpdateWorkbenchAuthChip(name, state);
            if (!isSelected && state != "WAITING_USER" && !wasWaiting) return;
            if (_pendingWorkbenchLogin is { } pendingSource && pendingSource != sourceId) return;
            workbenchLoginHint.Text = state switch
            {
                "WAITING_USER" => $"等待{name}登录，请在 WPF 可见浏览器中完成登录。",
                "NEEDS_LOGIN" => $"{name}需要登录，请点击「登录当前平台」。",
                "LOGIN_TIMEOUT" => $"{name}登录尚未确认，可以再次检查或登录。",
                "PAGE_CLOSED" => $"{name}页面已关闭，已停止等待登录。",
                "LOGIN_FAILED" => $"{name}登录会话保存失败，请查看日志。",
                _ => ""
            };
            workbenchLoginBanner.Visibility = workbenchLoginHint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        });
    }

    private void UpdateWorkbenchAuthChip(string name, string state)
    {
        var status = state switch
        {
            "AUTHENTICATED" => "已登录",
            "WAITING_USER" or "NEEDS_LOGIN" or "LOGIN_TIMEOUT" => "待登录",
            "BROWSER_NOT_READY" => "浏览器未就绪",
            "PAGE_CLOSED" => "页面已关闭",
            "LOGIN_FAILED" => "保存失败",
            _ => "登录未确认"
        };
        workbenchAuth.Text = $"{name} · {status}";
        workbenchAuthChip.Background = state switch
        {
            "AUTHENTICATED" => LoginConfirmedBrush,
            "WAITING_USER" or "NEEDS_LOGIN" or "LOGIN_TIMEOUT" => LoginPendingBrush,
            _ => LoginNeutralBrush
        };
    }

    private async Task<JsonElement> WorkbenchRequestAsync(string operation, object arguments)
    {
        var request = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = PipeProtocol.SchemaVersion,
            requestId = Guid.NewGuid().ToString("N"),
            sessionId = _controlSessionId,
            operation,
            arguments
        });
        return JsonSerializer.SerializeToElement(await RunControlRequestAsync(request, CancellationToken.None, fromWorkbench: true));
    }

    private async void ShowBrowser_Click(object sender, RoutedEventArgs e)
    {
        btnShowBrowser.IsEnabled = false;
        try
        {
            // 浏览器与页面由 Playwright 持有，先复用当前独立窗口。
            var hasWindow = PlaywrightUtil.TryShowOwnedBrowserWindow();
            if (PlaywrightUtil.IsReady)
            {
                try { await PlaywrightUtil.GetPageObject().BringToFrontAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
                catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
                {
                    if (!hasWindow) throw;
                }
                PlaywrightUtil.TryShowOwnedBrowserWindow();
            }
            else if (!hasWindow && SelectedWorkbenchPlatform is { } platform)
            {
                var response = await WorkbenchRequestAsync("browser.open", new { sourceId = platform.SourceId });
                if (ReadText(response, "status") != "SUCCESS")
                {
                    workbenchNotice.Text = ReadError(response);
                    return;
                }
                PlaywrightUtil.TryShowOwnedBrowserWindow();
            }

        }
        catch (Exception ex)
        {
            AppendLog($"显示浏览器失败：{ex.Message}");
        }
        finally { btnShowBrowser.IsEnabled = true; }
        await RefreshWorkbenchAuthAsync();
    }

    private async Task RefreshWorkbenchAuthAsync()
    {
        if (workbenchAuth == null || SelectedWorkbenchPlatform is not { } platform) return;
        workbenchAuth.Text = $"{platform.Name} · 正在检查";
        if (ResolveChromePlatform(platform.SourceId) is { } chrome)
        {
            workbenchAuth.Text = _chromeBridge.IsConnected(platform.SourceId)
                ? $"{chrome.Label} · Chrome 已连接" : $"{chrome.Label} · 请点击 Chrome 扩展";
            return;
        }
        try
        {
            var auth = await platform.Browser.GetAuthStatusAsync().WaitAsync(TimeSpan.FromSeconds(2));
            if (SelectedWorkbenchPlatform != platform) return;
            if (auth == "BROWSER_NOT_READY" && PlaywrightUtil.IsLoginPageClosed(platform.Browser.Site.Host))
                auth = "PAGE_CLOSED";
            UpdateWorkbenchAuthChip(platform.Name, auth);
        }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
        {
            if (SelectedWorkbenchPlatform == platform)
                workbenchAuth.Text = $"{platform.Name} · 登录未确认";
        }
    }

    private async void WorkbenchLogin_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWorkbenchPlatform is not { } platform) return;
        if (platform.SourceId is "yupao" or "boss" && _chromeBridge.IsConnected(platform.SourceId))
        {
            await RefreshWorkbenchAuthAsync();
            workbenchNotice.Text = $"Chrome 扩展已连接，请在{platform.Name}页面确认登录状态。";
            return;
        }
        if (_pendingWorkbenchLogin == platform.SourceId && PlaywrightUtil.IsReady)
        {
            ShowBrowser_Click(sender, e);
            return;
        }
        await RunWorkbenchActionAsync(async () =>
        {
            var reply = await WorkbenchRequestAsync("auth.login.start", new { sourceId = platform.SourceId });
            workbenchNotice.Text = ReadText(reply, "status") == "SUCCESS" ? $"{platform.Name}登录已确认。" : ReadError(reply);
            if (ResolveChromePlatform(platform.SourceId) == null) PlaywrightUtil.TryShowOwnedBrowserWindow();
            await RefreshWorkbenchAuthAsync();
        });
    }

    private async void WorkbenchSearch_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedWorkbenchPlatform is not { CanSearch: true } platform) return;
        var keyword = workbenchKeyword.Text.Trim();
        if (keyword.Length == 0)
        {
            workbenchNotice.Text = "请输入搜索关键词。";
            workbenchKeyword.Focus();
            return;
        }
        var parts = ParseWorkbenchLocation(workbenchLocation.Text, platform.SourceId);
        if (parts.Length > 2)
        {
            workbenchNotice.Text = "地区可填写城市，或城市 · 区县（例如广州 · 番禺）。";
            return;
        }

        await RunWorkbenchActionAsync(async () =>
        {
            // 工作台需要展示 JD 并进入人工审核，因此优先取得已核对的岗位 ID。
            var arguments = new Dictionary<string, object> { ["sourceId"] = platform.SourceId, ["keyword"] = keyword, ["mode"] = platform.Browser is IJobPlatformSummaryOperations ? "summary" : "full", ["maxResults"] = 12 };
            if (ResolveChromePlatform(platform.SourceId) != null && parts.Length > 0) arguments["city"] = parts[0];
            if (platform.CanSetLocation && parts.Length == 1) arguments["location"] = new { city = parts[0] };
            if (platform.CanSetLocation && parts.Length == 2) arguments["location"] = new { city = parts[0], district = parts[1] };
            workbenchJobs.ItemsSource = null;
            workbenchNotice.Text = $"正在搜索{platform.Name}岗位…";
            var reply = await WorkbenchRequestAsync("jobs.search", arguments);
            if (ReadText(reply, "status") != "SUCCESS")
            {
                workbenchNotice.Text = ReadError(reply);
                return;
            }
            var jobs = reply.GetProperty("data").GetProperty("jobs").EnumerateArray().Select(row =>
            {
                var job = new WorkbenchJob(row);
                if (job.SourceId == "job51" && job.JobId.Length > 0
                    && _applicationWorkflowStore.GetJob(job.JobId) is { } saved)
                    job.Description = saved.Description;
                return job;
            }).ToArray();
            workbenchJobs.ItemsSource = jobs;
            workbenchJobs.SelectedIndex = jobs.Length == 0 ? -1 : 0;
            workbenchNotice.Text = platform.Browser is IJobPlatformSummaryOperations
                ? $"已读取 {jobs.Length} 条岗位摘要，可用于初筛。"
                : $"搜索完成，共 {jobs.Length} 条岗位。";
            AppendLog(workbenchNotice.Text);
            await RefreshWorkbenchAuthAsync();
        });
    }

    private static string[] ParseWorkbenchLocation(string text, string sourceId)
    {
        var parts = text.Split(['·', '/', '、', ',', '，', ' ', '\t', '\u3000'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (sourceId != "zhilian" || parts.Length != 1) return parts;

        // 连写时只识别智联已知城市，其他地名可继续用分隔符明确城市和区县。
        var value = parts[0];
        var city = Enum.GetValues<ZhilianCityCode>().Where(code => code != ZhilianCityCode.NULL)
            .Select(code => code.GetDescription()).OrderByDescending(name => name.Length)
            .FirstOrDefault(name => value.StartsWith(name, StringComparison.Ordinal));
        if (city == null) return parts;

        var district = value[city.Length..].TrimStart('市').Trim();
        return district.Length == 0 ? [city] : [city, district];
    }

    private void WorkbenchJob_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshWorkbenchSelection();

    private void RefreshWorkbenchSelection()
    {
        if (workbenchJobs == null || workbenchJobTitle == null || btnWorkbenchApply == null) return;
        var job = workbenchJobs.SelectedItem as WorkbenchJob;
        var platform = SelectedWorkbenchPlatform;
        var jobOperations = ResolveBrowserOperations(job?.SourceId);
        workbenchJobTitle.Text = job?.Title ?? "选择岗位";
        workbenchJobPlatform.Text = job == null ? "" : $"来源 · {job.Platform}";
        workbenchDescription.Text = job?.Description ?? "";
        workbenchMatch.Text = job == null ? "" : job.MatchReason;
        workbenchPlatform.IsEnabled = !_workbenchBusy;
        workbenchKeyword.IsEnabled = !_workbenchBusy && platform?.CanSearch == true;
        workbenchLocation.IsEnabled = !_workbenchBusy && (platform?.CanSetLocation == true || ResolveChromePlatform(platform?.SourceId) != null);
        btnWorkbenchSearch.IsEnabled = !_workbenchBusy && platform?.CanSearch == true;
        btnWorkbenchLogin.IsEnabled = !_workbenchBusy && platform != null;
        btnWorkbenchBlacklist.IsEnabled = !_workbenchBusy && jobOperations != null &&
            !string.IsNullOrWhiteSpace(job?.Company);
        btnWorkbenchDetail.IsEnabled = !_workbenchBusy && (ResolveChromePlatform(job?.SourceId) != null || jobOperations is IJobPlatformSearchOperations) &&
            job != null && (job.ResultRef.Length > 0 || job.JobId.Length > 0);
        var isJob51 = job?.SourceId == "job51";
        btnWorkbenchDetail.Visibility = isJob51 ? Visibility.Collapsed : Visibility.Visible;
        btnWorkbenchExternalDetail.Visibility = isJob51 ? Visibility.Visible : Visibility.Collapsed;
        btnWorkbenchPasteDetail.Visibility = isJob51 ? Visibility.Visible : Visibility.Collapsed;
        btnWorkbenchExternalDetail.IsEnabled = !_workbenchBusy && GetJob51DetailUri(job) != null;
        btnWorkbenchPasteDetail.IsEnabled = !_workbenchBusy && job?.JobId.Length > 0;
        btnWorkbenchMatch.IsEnabled = !_workbenchBusy && job?.Description.Length > 0 && job.JobId.Length > 0;

        var application = job?.JobId.Length > 0 ? _applicationWorkflowStore.FindLatestApplication(job.JobId) : null;
        var state = application?.State;
        var isChrome = job?.SourceId is "yupao" or "boss";
        btnYupaoCompare.Visibility = isChrome ? Visibility.Visible : Visibility.Collapsed;
        btnYupaoCompare.IsEnabled = !_workbenchBusy && isChrome;
        btnYupaoGreeting.Visibility = isChrome ? Visibility.Visible : Visibility.Collapsed;
        var uncertain = isChrome && application is { Action: "send_greeting", State: "SUBMISSION_UNCERTAIN" };
        btnYupaoGreeting.Content = uncertain ? "核对待确认的招呼语" : "填写招呼语";
        btnYupaoGreeting.IsEnabled = !_workbenchBusy && isChrome && (uncertain ||
            (job!.Description.Length > 0 && !_applicationWorkflowStore.IsRecordedSubmitted(job.JobId, "send_greeting")));
        btnWorkbenchApply.Content = isChrome ? "准备发送简历" : state == "APPROVED" && application?.AutonomousGrantId == null ? "提交已批准的申请" : "准备投递";
        btnWorkbenchApply.IsEnabled = !_workbenchBusy && jobOperations is IJobPlatformApplicationOperations &&
            job is { Applied: false } && job.JobId.Length > 0 && (job.Description.Length > 0 || job.SourceId == "job51") &&
            (state is null or "CANCELLED" or "EXPIRED" or "NEEDS_HUMAN" ||
                (state == "APPROVED" && application?.AutonomousGrantId == null));
        if (isChrome) btnWorkbenchApply.IsEnabled = !_workbenchBusy && job!.Description.Length > 0;
    }

    private void RefreshWorkbenchApproval()
    {
        if (workbenchApproval == null) return;
        workbenchApproval.Text = _applicationReviewWindows.Count == 0 ? "无待审申请" : $"等待确认 · {_applicationReviewWindows.Count}";
        RefreshWorkbenchSelection();
    }

    private static Uri? GetJob51DetailUri(WorkbenchJob? job)
    {
        // 只打开该卡片提供的 51job 官方候选详情地址。
        return job?.SourceId == "job51" && Uri.TryCreate(job.CandidateUrl, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "jobs.51job.com" && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo) ? uri : null;
    }

    private void WorkbenchExternalDetail_Click(object sender, RoutedEventArgs e)
    {
        var job = workbenchJobs.SelectedItem as WorkbenchJob;
        var uri = GetJob51DetailUri(job);
        if (job == null || uri == null) return;
        try
        {
            // 通过系统打开链接，让用户在日常使用的浏览器里完成站点验证。
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            workbenchNotice.Text = $"请在浏览器核对「{job.Title}」的公司和标题，再粘贴 JD。";
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            workbenchNotice.Text = $"打开系统浏览器失败：{ex.Message}";
        }
    }

    private void WorkbenchPasteDetail_Click(object sender, RoutedEventArgs e)
    {
        if (workbenchJobs.SelectedItem is not WorkbenchJob { SourceId: "job51", JobId.Length: > 0 } job
            || _applicationWorkflowStore.GetJob(job.JobId) is not { SourceId: "job51" } storedJob)
            return;

        var input = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 220, Text = storedJob.Description
        };
        var save = new Button { Content = "保存 JD", IsDefault = true, Margin = new Thickness(0, 10, 0, 0) };
        var layout = new StackPanel { Margin = new Thickness(18) };
        layout.Children.Add(new TextBlock
        {
            Text = $"{job.Title} · {job.Company}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        layout.Children.Add(input);
        layout.Children.Add(save);
        var dialog = new Window
        {
            Title = "粘贴 51job 职位描述", Owner = this, Width = 600, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = layout
        };
        save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        input.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        save.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true) return;

        // 重新读取当前岗位对象，保留窗口打开期间可能更新的投递决策。
        if (_applicationWorkflowStore.GetJob(job.JobId) is not { SourceId: "job51" } current) return;
        var previousDescription = current.Description;
        try
        {
            current.Description = input.Text.Trim();
            _applicationWorkflowStore.SaveJob(current);
            job.Description = current.Description;
            workbenchNotice.Text = "已保存此岗位的手动粘贴 JD。";
            RefreshWorkbenchSelection();
        }
        catch (Exception ex)
        {
            current.Description = previousDescription;
            workbenchNotice.Text = $"保存 JD 失败：{ex.Message}";
        }
    }

    private async void WorkbenchDetail_Click(object sender, RoutedEventArgs e)
    {
        if (workbenchJobs.SelectedItem is not WorkbenchJob job) return;
        await RunWorkbenchActionAsync(async () =>
        {
            if (await ReadWorkbenchDetailAsync(job))
                workbenchNotice.Text = "已读取并核对职位描述。";
        });
    }

    private async Task<bool> ReadWorkbenchDetailAsync(WorkbenchJob job, bool temporary = false)
    {
        object arguments = temporary ? new { jobId = job.JobId, temporary = true }
            : job.JobId.Length > 0 ? new { jobId = job.JobId } : new { resultRef = job.ResultRef };
        var reply = await WorkbenchRequestAsync("jobs.detail", arguments);
        if (ReadText(reply, "status") != "SUCCESS")
        {
            workbenchNotice.Text = ReadError(reply);
            return false;
        }
        var data = reply.GetProperty("data");
        job.JobId = ReadText(data, "jobId");
        job.Description = ReadText(data, "description");
        job.MatchReason = "";
        job.MatchStatus = "";
        job.FitLevel = null;
        if (ResolveChromePlatform(job.SourceId) != null)
        {
            job.Company = ReadText(data, "company");
            job.Location = ReadText(data, "location");
            job.Salary = ReadText(data, "salary");
            workbenchJobs.Items.Refresh();
        }
        return true;
    }

    private async void WorkbenchMatch_Click(object sender, RoutedEventArgs e)
    {
        if (workbenchJobs.SelectedItem is not WorkbenchJob job) return;
        await RunWorkbenchActionAsync(async () =>
        {
            workbenchNotice.Text = "正在用已保存的简历画像匹配…";
            if (await MatchWorkbenchJobAsync(job))
                workbenchNotice.Text = "画像匹配完成。";
        });
    }

    private async Task<bool> MatchWorkbenchJobAsync(WorkbenchJob job)
    {
        var reply = await WorkbenchRequestAsync("jobs.match", new { jobId = job.JobId });
        if (ReadText(reply, "status") != "SUCCESS")
        {
            workbenchNotice.Text = ReadError(reply);
            return false;
        }
        var data = reply.GetProperty("data");
        var status = job.MatchStatus = ReadText(data, "status");
        job.FitLevel = status == "Matched" && data.TryGetProperty("fitLevel", out var level) &&
            level.ValueKind == JsonValueKind.Number ? level.GetInt32() : null;
        var label = status switch
        {
            "Matched" => job.FitLevel switch { 3 => "直接匹配", 2 => "部分匹配", 1 => "可迁移", _ => "匹配" },
            "NeedsReview" => "待核实",
            "NotMatched" => "不匹配",
            _ => ""
        };
        job.MatchReason = $"{label} · {ReadText(data, "reason")}";
        return true;
    }

    private async void WorkbenchApply_Click(object sender, RoutedEventArgs e)
    {
        if (workbenchJobs.SelectedItem is not WorkbenchJob job) return;
        if (ResolveChromePlatform(job.SourceId) is { } chrome)
        {
            await RunWorkbenchActionAsync(() => PrepareChromeFromWorkbenchAsync(chrome, job, "send_resume"));
            return;
        }
        await RunWorkbenchActionAsync(async () =>
        {
            var existing = _applicationWorkflowStore.FindLatestApplication(job.JobId);
            if (existing is { State: "APPROVED", AutonomousGrantId: null })
            {
                var receipt = await WorkbenchRequestAsync("application.submit", new { applicationId = existing.ApplicationId });
                var data = receipt.GetProperty("data");
                workbenchNotice.Text = ReadText(receipt, "status") == "SUCCESS" ? ReadText(data, "evidence") : ReadError(receipt);
                return;
            }
            var response = await WorkbenchRequestAsync("application.decide", new
            {
                jobId = job.JobId, decision = "apply", prepare = true,
                reason = job.MatchReason.Length > 0 ? job.MatchReason : job.SourceId == "job51"
                    ? "用户在工作台查看列表摘要后选择此岗位。" : "用户在工作台查看职位描述后选择此岗位。"
            });
            workbenchNotice.Text = ReadText(response, "status") == "WAITING_CONFIRM"
                ? "请在审核窗口确认。确认后可在工作台提交。" : ReadError(response);
        });
    }

    private async Task RunWorkbenchActionAsync(Func<Task> action)
    {
        if (_workbenchBusy) return;
        if (_viewModel.IsRunning)
        {
            workbenchNotice.Text = "独立任务正在使用浏览器，请在任务结束后再操作。";
            return;
        }
        _workbenchBusy = true;
        workbenchJobs.IsEnabled = false;
        RefreshWorkbenchSelection();
        try { await action(); }
        catch (Exception ex)
        {
            workbenchNotice.Text = $"操作失败：{ex.Message}";
        }
        finally
        {
            _workbenchBusy = false;
            workbenchJobs.IsEnabled = true;
            RefreshWorkbenchSelection();
        }
    }

    private static string ReadText(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? "" : "";

    private static string ReadError(JsonElement reply) =>
        reply.TryGetProperty("error", out var error) && ReadText(error, "message") is { Length: > 0 } message
            ? message : "当前操作未完成，请查看执行日志。";
}
