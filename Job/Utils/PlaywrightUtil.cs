using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using System.Diagnostics;
using System.IO;
using System.Numerics.Colors;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace JobsManage.Utils;

/// <summary>
/// Playwright浏览器自动化工具类
/// </summary>
public class PlaywrightUtil : IDisposable
{
    private static IPlaywright? _playwright;
    private static IBrowser? _browser;
    private static IBrowserContext? _context;
    private static IPage? _page;
    private static ILogger<PlaywrightUtil>? _logger;
    private static bool _initialized = false;
    private static readonly HashSet<IPage> _diagnosticPages = new();
    private static IBrowserContext? _diagnosticContext;
    private static readonly SemaphoreSlim _initializationGate = new(1, 1);

    public static bool IsReady => _initialized && _browser?.IsConnected == true && _page != null && !_page.IsClosed;

    public static bool IsLoginPageClosed(string host) =>
        _initialized && _page is { IsClosed: true } page && Uri.TryCreate(page.Url, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reports browser and page liveness owned by this WPF process.</summary>
    public static (bool ControllerInitialized, bool BrowserProcessConnected, int ContextCount, int PageCount, int OwnedBrowserProcessCount, int OwnedBrowserWindowCount, string? CurrentPageUrl) GetRuntimeStatus()
    {
        var browser = _browser;
        var ownedBrowser = GetOwnedBrowserProcessStatus();
        if (browser == null) return (_initialized, false, 0, 0, ownedBrowser.ProcessCount, ownedBrowser.WindowCount, null);
        try
        {
            var connected = browser.IsConnected;
            if (!connected) return (_initialized, false, 0, 0, ownedBrowser.ProcessCount, ownedBrowser.WindowCount, null);
            var contexts = browser.Contexts;
            var pages = contexts.SelectMany(context => context.Pages).Where(page => !page.IsClosed).ToArray();
            var activePage = _page != null && !_page.IsClosed ? _page : pages.LastOrDefault();
            return (_initialized, true, contexts.Count, pages.Length, ownedBrowser.ProcessCount, ownedBrowser.WindowCount, activePage?.Url);
        }
        catch
        {
            return (_initialized, false, 0, 0, ownedBrowser.ProcessCount, ownedBrowser.WindowCount, null);
        }
    }

    private static (int ProcessCount, int WindowCount) GetOwnedBrowserProcessStatus()
    {
        var owned = GetOwnedBrowserWindows();
        return (owned.ProcessCount, owned.Windows.Length);
    }

    /// <summary>只激活由当前 WPF 进程启动的浏览器窗口。</summary>
    public static bool TryShowOwnedBrowserWindow()
    {
        var windows = GetOwnedBrowserWindows().Windows;
        if (windows.Length == 0) return false;
        foreach (var window in windows)
        {
            if (IsIconic(window)) ShowWindowAsync(window, 9); // SW_RESTORE
            if (SetForegroundWindow(window)) break;
        }
        return true;
    }

    private static (int ProcessCount, IntPtr[] Windows) GetOwnedBrowserWindows()
    {
        if (!OperatingSystem.IsWindows()) return (0, []);
        var snapshot = CreateToolhelp32Snapshot(0x00000002, 0);
        if (snapshot == new IntPtr(-1)) return (0, []);
        try
        {
            var parents = new Dictionary<int, int>();
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (Process32First(snapshot, ref entry))
            {
                do { parents[(int)entry.ProcessId] = (int)entry.ParentProcessId; }
                while (Process32Next(snapshot, ref entry));
            }

            var descendants = new HashSet<int> { Environment.ProcessId };
            var pending = new Queue<int>();
            pending.Enqueue(Environment.ProcessId);
            while (pending.Count > 0)
            {
                var parent = pending.Dequeue();
                foreach (var child in parents.Where(pair => pair.Value == parent).Select(pair => pair.Key))
                    if (descendants.Add(child)) pending.Enqueue(child);
            }

            var browserPids = descendants.Where(pid => pid != Environment.ProcessId)
                .Where(pid =>
                {
                    try
                    {
                        using var process = Process.GetProcessById(pid);
                        return process.ProcessName.Equals("chrome", StringComparison.OrdinalIgnoreCase) ||
                               process.ProcessName.Equals("chromium", StringComparison.OrdinalIgnoreCase);
                    }
                    catch { return false; }
                }).ToArray();
            var windows = browserPids.Select(pid =>
            {
                try
                {
                    using var process = Process.GetProcessById(pid);
                    return process.HasExited ? IntPtr.Zero : process.MainWindowHandle;
                }
                catch { return IntPtr.Zero; }
            }).Where(handle => handle != IntPtr.Zero).ToArray();
            return (browserPids.Length, windows);
        }
        catch
        {
            return (0, []);
        }
        finally { CloseHandle(snapshot); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExecutableName;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr handle);

    /// <summary>
    /// 初始化Playwright
    /// </summary>
    public static async Task InitAsync(ILogger<PlaywrightUtil>? logger = null)
    {
        await _initializationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await InitializeCoreAsync(logger).ConfigureAwait(false);
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    private static async Task InitializeCoreAsync(ILogger<PlaywrightUtil>? logger)
    {
        if (_initialized && _browser?.IsConnected == true)
        {
            if (_page == null || _page.IsClosed)
            {
                _context = await _browser.NewContextAsync(new() { ViewportSize = ViewportSize.NoViewport }).ConfigureAwait(false);
                _page = await _context.NewPageAsync().ConfigureAwait(false);
            }
            return;
        }

        _initialized = false;
        _playwright?.Dispose();

        _logger = logger;

        var stage = "创建 Playwright 驱动";
        try
        {
            if (PlaywrightDriverEnvironment.Configure())
                _logger?.LogInformation("已为 Playwright 驱动移除本进程中不兼容的 NODE_OPTIONS 选项 --use-env-proxy");
            _playwright = await Playwright.CreateAsync().ConfigureAwait(false);


            var launchOptions = new BrowserTypeLaunchOptions
            {
                Headless = false,
                // Use the Chromium revision pinned to Microsoft.Playwright. Mixing the
                // latest installed Chrome with Playwright produced BOSS about:blank redirects.
                Channel = null,
                Args= new[]{"--disable-blink-features=AutomationControlled" }
            };



            stage = "启动 Chromium 浏览器";
            _browser = await _playwright.Chromium.LaunchAsync(launchOptions).ConfigureAwait(false);

            // 让网页视口随实际窗口变化，支持缩放和最大化。
            _context = await _browser.NewContextAsync(new() { ViewportSize = ViewportSize.NoViewport }).ConfigureAwait(false);

            // 创建页面
            _page = await _context.NewPageAsync().ConfigureAwait(false);


            _initialized = true;
            _logger?.LogInformation("Playwright初始化成功");
        }
        catch (Exception ex)
        {
            _playwright?.Dispose();
            _playwright = null;
            _browser = null;
            _context = null;
            _page = null;
            _initialized = false;
            _logger?.LogError(ex, "Playwright初始化失败，阶段：{Stage}", stage);
            var hint = stage == "创建 Playwright 驱动"
                ? "驱动进程退出，尚未启动浏览器。请关闭程序并重新生成 MonkeyJob，检查输出目录中的 .playwright 驱动文件与安全软件拦截记录。"
                : $"请运行 powershell -NoProfile -File \"{System.IO.Path.Combine(AppContext.BaseDirectory, "playwright.ps1")}\" install chromium，安装与当前依赖对应的浏览器。";
            throw new InvalidOperationException($"{stage}失败：{hint} 原始错误：{ex.Message}", ex);
        }
    }

    /// <summary>
    /// 初始化Playwright（同步版本，向后兼容）
    /// </summary>
    public static void Init(ILogger<PlaywrightUtil>? logger = null)
    {
        InitAsync(logger).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 获取页面对象
    /// </summary>
    public static IPage GetPageObject()
    {
        if (!_initialized || _browser?.IsConnected != true || _page == null || _page.IsClosed)
            throw new InvalidOperationException("Playwright未初始化，请先调用Init方法");

        return _page;
    }

    /// <summary>
    /// 等待指定秒数
    /// </summary>
    public static void Sleep(int seconds)
    {
        Thread.Sleep(seconds * 1000);
    }

    /// <summary>
    /// 等待元素出现
    /// </summary>
    public static async Task WaitForElement(string selector, int timeoutMs = 10000)
    {
        if (_page == null) return;

        try
        {
            await _page.WaitForSelectorAsync(selector, new PageWaitForSelectorOptions
            {
                Timeout = timeoutMs
            });
        }
        catch (TimeoutException)
        {
            _logger?.LogWarning("等待元素超时: {Selector}", selector);
            throw;
        }
    }

    /// <summary>
    /// 等待页面完全加载（包括CSS和JavaScript）
    /// </summary>
    public static async Task WaitForPageLoad(int timeoutMs = 30000)
    {
        if (_page == null) return;

        try
        {
            // 等待页面加载完成
            await _page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
            {
                Timeout = timeoutMs
            });

            // 额外等待确保CSS渲染完成
            await _page.WaitForTimeoutAsync(1000);

            _logger?.LogInformation("页面加载完成");
        }
        catch (TimeoutException)
        {
            _logger?.LogWarning("页面加载超时");
            throw;
        }
    }

    /// <summary>
    /// 导航到URL并等待页面完全加载
    /// </summary>
    public static async Task GoToUrl(string url, int timeoutMs = 30000)
    {
        if (_page == null) return;
        
        try
        {
            _logger?.LogInformation("导航到: {Url}", url);
            await _page.GotoAsync(url, new PageGotoOptions
            {
                Timeout = timeoutMs,
                WaitUntil = WaitUntilState.NetworkIdle
            });
            
            // 等待页面完全加载
            await WaitForPageLoad(timeoutMs);
            
            _logger?.LogInformation("页面导航完成");
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "导航到URL失败: {Url}", url);
            throw;
        }
    }

    /// <summary>
    /// 打开浏览器并导航到指定URL，等待用户手动登录
    /// </summary>
    public static async Task<IPage> OpenBrowserForLogin(string url, string cookiePath, int timeoutMs = 60000, Action<string>? diagnosticLog = null, bool loadSavedCookies = true)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var target) ||
            (target.Scheme != Uri.UriSchemeHttps && target.Scheme != Uri.UriSchemeHttp))
            throw new ArgumentException("登录地址必须为有效的 HTTP 或 HTTPS 网址", nameof(url));
        await InitAsync();
        // 每个平台的手动登录使用独立标签页。旧的登录等待任务继续绑定旧页，
        // 不会因为用户切换平台而把另一个站点误判为登录成功。
        var page = await _context!.NewPageAsync().ConfigureAwait(false);
        _page = page;
        AttachContextDiagnostics(page.Context, diagnosticLog);
        AttachPageDiagnostics(page, diagnosticLog);
        
        try
        {
            diagnosticLog?.Invoke($"Playwright浏览器已连接，版本: {_browser?.Version ?? "未知"}");
            _logger?.LogInformation("打开浏览器等待用户登录: {Url}", url);
            
            // 先尝试加载已有的cookie
            if (loadSavedCookies && IsCookieValid(cookiePath))
            {
                await LoadCookies(cookiePath);
                _logger?.LogInformation("已加载保存的Cookie");
            }
            
            // 导航到目标页面
            await page.BringToFrontAsync();
            var response = await page.GotoAsync(url, new PageGotoOptions
            {
                Timeout = timeoutMs,
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
            if (response != null && response.Status >= 400)
                throw new InvalidOperationException($"登录页面返回 HTTP {response.Status}，请检查网络或登录地址。");
            await page.Locator("body").WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = timeoutMs
            });
            
            _logger?.LogInformation("登录页面已打开: {Url}", new Uri(page.Url).GetLeftPart(UriPartial.Path));
            _logger?.LogInformation("登录完成后，系统会自动保存Cookie，下次启动将自动登录");
            return page;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "打开浏览器失败: {Url}", url);
            throw;
        }
    }

    private static void AttachPageDiagnostics(IPage page, Action<string>? diagnosticLog)
    {
        if (!_diagnosticPages.Add(page)) return;
        var pageId = page.GetHashCode().ToString("x");

        page.FrameNavigated += (_, frame) =>
        {
            if (frame.ParentFrame != null) return;
            var url = frame.Url;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                url = uri.GetLeftPart(UriPartial.Path); // avoid logging query strings/tokens
            _logger?.LogWarning("浏览器标签页 {PageId} 主页面导航到: {Url}", pageId, url);
            diagnosticLog?.Invoke($"浏览器标签页 {pageId} 主页面导航到: {url}");
        };
        page.Crash += (_, _) =>
        {
            _logger?.LogError("浏览器页面发生崩溃");
            diagnosticLog?.Invoke("浏览器页面发生崩溃");
        };
        page.Close += (_, _) =>
        {
            _logger?.LogWarning("浏览器页面被关闭");
            diagnosticLog?.Invoke("浏览器页面被关闭");
        };
        page.PageError += (_, error) =>
        {
            _logger?.LogWarning("页面脚本错误: {Error}", error);
            diagnosticLog?.Invoke($"页面脚本错误: {error}");
        };
        page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning")
            {
                // 51Job 前端关于已有 meta 标签设置缩放比例的提示属于无影响的页面噪声。
                if (message.Type == "warning" &&
                    message.Text.Contains("将根据已有的meta标签来设置缩放比例", StringComparison.Ordinal))
                    return;

                var source = FormatDiagnosticLocation(message.Location);
                diagnosticLog?.Invoke($"网页控制台 {message.Type} [{source}]: {message.Text}");
            }
        };
        page.RequestFailed += (_, request) =>
        {
            var failure = request.Failure ?? "未知网络错误";
            // 页面切换时未完成的追踪、信箱预取等请求会被浏览器主动中止，
            // Playwright 将其报告为 ERR_ABORTED。这是导航过程中的正常现象，避免误报。
            if (failure.Contains("ERR_ABORTED", StringComparison.OrdinalIgnoreCase))
                return;

            diagnosticLog?.Invoke($"网页资源请求失败 [{SanitizeDiagnosticUrl(request.Url)}]: {failure}");
        };
    }

    private static void AttachContextDiagnostics(IBrowserContext context, Action<string>? diagnosticLog)
    {
        if (ReferenceEquals(_diagnosticContext, context)) return;
        _diagnosticContext = context;
        context.Page += (_, newPage) =>
        {
            diagnosticLog?.Invoke($"浏览器新建标签页: {newPage.GetHashCode():x}");
            AttachPageDiagnostics(newPage, diagnosticLog);
        };
    }

    private static string SanitizeDiagnosticUrl(string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return uri.GetLeftPart(UriPartial.Path);
        return value;
    }

    private static string FormatDiagnosticLocation(string location)
    {
        var lastColon = location.LastIndexOf(':');
        var previousColon = lastColon > 0 ? location.LastIndexOf(':', lastColon - 1) : -1;
        if (previousColon > 0 &&
            int.TryParse(location[(previousColon + 1)..lastColon], out _) &&
            int.TryParse(location[(lastColon + 1)..], out _))
        {
            return SanitizeDiagnosticUrl(location[..previousColon]) + location[previousColon..];
        }
        return SanitizeDiagnosticUrl(location);
    }

    /// <summary>
    /// 检查是否已登录（通过检查特定元素或URL）
    /// </summary>
    public static async Task<bool> CheckLoginStatus(IPage page, string expectedHost, string authenticatedIndicatorSelector)
    {
        if (page == null || page.IsClosed) return false;
        
        try
        {
            // 页面必须仍在发起登录的平台域名内；空白页、跨平台导航和登录中转页一律不算成功。
            var currentUrl = page.Url;
            if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                !(uri.Host.Equals(expectedHost, StringComparison.OrdinalIgnoreCase) ||
                  uri.Host.EndsWith("." + expectedHost, StringComparison.OrdinalIgnoreCase)))
                return false;

            if (expectedHost.Equals("yupao.com", StringComparison.OrdinalIgnoreCase) &&
                await JobsManage.Platforms.YupaoPlatform.RequiresLoginAsync(page, uri).ConfigureAwait(false))
                return false;

            // 只接受平台页面上明确的登录后元素；仅凭 URL 离开登录页会把公开首页误判为已登录。
            var indicators = page.Locator(authenticatedIndicatorSelector);
            var count = await indicators.CountAsync().ConfigureAwait(false);
            for (var i = 0; i < count; i++)
            {
                if (await indicators.Nth(i).IsVisibleAsync().ConfigureAwait(false)) return true;
            }

            // The authenticated Zhaopin header can also expose both the personal center and a logout action.
            if (expectedHost.Equals("zhaopin.com", StringComparison.OrdinalIgnoreCase))
            {
                var pageText = await page.Locator("body").InnerTextAsync().ConfigureAwait(false);
                if (pageText.Contains("个人中心", StringComparison.Ordinal) &&
                    pageText.Contains("退出", StringComparison.Ordinal))
                    return true;
            }

            // 51Job 新版页面不一定继续显示旧版“在线简历”链接；登录后的账户菜单
            // 通常会同时提供简历入口和退出入口。两者同时出现才作为登录标志。
            if (expectedHost.Equals("51job.com", StringComparison.OrdinalIgnoreCase))
            {
                var pageText = await page.Locator("body").InnerTextAsync().ConfigureAwait(false);
                var hasResumeEntry = pageText.Contains("我的简历", StringComparison.Ordinal) ||
                                     pageText.Contains("简历中心", StringComparison.Ordinal) ||
                                     pageText.Contains("在线简历", StringComparison.Ordinal);
                var hasLogoutEntry = pageText.Contains("退出登录", StringComparison.Ordinal) ||
                                     pageText.Contains("退出", StringComparison.Ordinal);
                if (hasResumeEntry && hasLogoutEntry)
                    return true;

                var accountMenu = page.Locator("a.uname, .uname, [class*='user-name'], [class*='userName']");
                if (await accountMenu.CountAsync().ConfigureAwait(false) > 0 &&
                    await accountMenu.First.IsVisibleAsync().ConfigureAwait(false))
                    return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "检查登录状态失败");
            return false;
        }
    }

    /// <summary>
    /// 等待用户登录完成
    /// </summary>
    public static async Task<bool> WaitForLogin(IPage page, string cookiePath, string expectedHost, string authenticatedIndicatorSelector, int timeoutMs = 300000, CancellationToken cancellationToken = default) // 5分钟超时
    {
        if (page == null || page.IsClosed) return false;
        
        _logger?.LogInformation("等待用户登录...");
        
        var startTime = DateTime.Now;
        var isLoggedIn = false;
        
        while (!isLoggedIn && (DateTime.Now - startTime).TotalMilliseconds < timeoutMs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (page.IsClosed || _browser?.IsConnected != true)
                return false;
            if (_page != page)
            {
                _logger?.LogWarning("当前登录标签页已被另一个平台替换，结束旧平台的登录等待，不保存Cookie: {Host}", expectedHost);
                return false;
            }

            // 检查登录状态
            isLoggedIn = await CheckLoginStatus(page, expectedHost, authenticatedIndicatorSelector);
            
            if (isLoggedIn)
            {
                _logger?.LogInformation("检测到用户已登录");
                
                // 保存Cookie
                if (!await SaveCookies(cookiePath, page, expectedHost))
                    throw new IOException($"登录已确认，但平台 Cookie 保存失败：{cookiePath}");

                _logger?.LogInformation("Cookie已保存: {Path}", cookiePath);
                break;
            }
            
            // 等待5秒后再次检查
            await Task.Delay(1000, cancellationToken);
        }
        
        if (!isLoggedIn)
        {
            _logger?.LogWarning("等待登录超时");
        }
        return isLoggedIn;
    }

    /// <summary>
    /// 检查Cookie是否有效
    /// </summary>
    public static bool IsCookieValid(string cookiePath)
    {
        try
        {
            if (!File.Exists(cookiePath))
                return false;

            return ReadUnexpiredCookies(cookiePath).Count > 0;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "检查Cookie有效性失败");
            return false;
        }
    }

    private static List<Cookie> ReadUnexpiredCookies(string cookiePath)
    {
        var json = File.ReadAllText(cookiePath);
        var cookies = JsonSerializer.Deserialize<List<Cookie>>(json) ?? new List<Cookie>();
        var nowUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return cookies
            // Playwright uses -1 for session cookies (no explicit expiry).
            .Where(cookie => cookie.Expires <= 0 || cookie.Expires > nowUnixSeconds)
            .ToList();
    }

    /// <summary>
    /// 加载Cookie
    /// </summary>
    public static async Task LoadCookies(string cookiePath)
    {
        if (_page == null || !File.Exists(cookiePath))
            return;

        try
        {
            var cookies = ReadUnexpiredCookies(cookiePath);
            if (cookies.Count > 0)
            {
                await _page.Context.AddCookiesAsync(cookies);
                _logger?.LogInformation("未过期Cookie加载成功，共{Count}个", cookies.Count);
            }
            else
                _logger?.LogInformation("Cookie均已过期或文件中没有Cookie，跳过加载");
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "加载Cookie失败");
        }
    }

    /// <summary>
    /// 保存Cookie
    /// </summary>
    public static async Task<bool> SaveCookies(string cookiePath, IPage? page = null, string? expectedHost = null)
    {
        page ??= _page;
        if (page == null || page.IsClosed) return false;

        try
        {
            var cookies = await page.Context.CookiesAsync();
            if (!string.IsNullOrWhiteSpace(expectedHost))
            {
                var normalizedHost = expectedHost.Trim().TrimStart('.');
                cookies = cookies
                    .Where(cookie =>
                    {
                        var cookieDomain = cookie.Domain.TrimStart('.');
                        return cookieDomain.Equals(normalizedHost, StringComparison.OrdinalIgnoreCase) ||
                               cookieDomain.EndsWith("." + normalizedHost, StringComparison.OrdinalIgnoreCase);
                    })
                    .ToList();
            }

            if (cookies.Count == 0)
            {
                _logger?.LogWarning("未找到 {Host} 域名的Cookie，未写入文件: {Path}", expectedHost ?? "当前页面", cookiePath);
                return false;
            }

            var json = JsonSerializer.Serialize(cookies, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            // 确保目录存在
            var directory = Path.GetDirectoryName(cookiePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            var fullPath = Path.GetFullPath(cookiePath);
            File.WriteAllText(fullPath, json);
            _logger?.LogInformation("Cookie保存成功，共 {Count} 个，域名范围: {Host}，文件: {Path}", cookies.Count, expectedHost ?? "全部", fullPath);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "保存Cookie失败");
            return false;
        }
    }


    /// <summary>
    /// 关闭浏览器
    /// </summary>
    public static void Close()
    {
        try
        {
            _browser?.CloseAsync().GetAwaiter().GetResult();
            _playwright?.Dispose();
            _initialized = false;
            _logger?.LogInformation("Playwright已关闭");
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "关闭Playwright时发生错误");
        }
    }

    public void Dispose()
    {
        Close();
    }

    public static async Task InstallPlaywrightBrowsers()
    {
        PlaywrightDriverEnvironment.Configure();
        using var playwright = await Playwright.CreateAsync().ConfigureAwait(false);
        var chromiumPath = playwright.Chromium.ExecutablePath;
        if (File.Exists(chromiumPath)) return;

        _logger?.LogInformation("未找到当前 Playwright 版本需要的 Chromium，正在安装浏览器...");
        var exitCode = Microsoft.Playwright.Program.Main(new[] { "install", "chromium" });
        if (exitCode != 0 || !File.Exists(chromiumPath))
            throw new InvalidOperationException($"Chromium 安装失败（退出码 {exitCode}）。请检查网络后重试。期望位置：{chromiumPath}");
    }


}
