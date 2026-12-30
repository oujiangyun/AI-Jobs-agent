using JobsManage.Interfaces;
using JobsManage.Utils;
using Microsoft.Playwright;

namespace JobsManage.Platforms;

/// <summary>智联搜索页、地区弹窗和独立详情页的浏览器操作。</summary>
internal sealed partial class ZhilianBrowserOperations() : PlatformBrowserOperations(() =>
    new("zhaopin.com", "https://passport.zhaopin.com/login", "https://www.zhaopin.com/",
        "Data/zhilian_cookie.json", SearchSelectors.LoadLoginIndicator("zhilian"), "智联招聘")),
    IJobPlatformSearchOperations, IJobPlatformLocationOperations, IJobPlatformApplicationOperations
{
    public async Task OpenSearchAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await PlaywrightUtil.InitAsync();
        var page = PlaywrightUtil.GetPageObject();
        if (Uri.TryCreate(page.Url, UriKind.Absolute, out var current) &&
            IsHost("zhaopin.com", current.Host) && current.AbsolutePath.Equals("/jobs/", StringComparison.OrdinalIgnoreCase))
        {
            await DismissMessageGuideAsync(page, cancellationToken);
            return;
        }
        await page.GotoAsync("https://www.zhaopin.com/jobs/", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15000 });
        await DismissMessageGuideAsync(page, cancellationToken);
    }

    private static async Task DismissMessageGuideAsync(IPage page, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var uri) ||
            !IsHost("zhaopin.com", uri.Host) || !uri.AbsolutePath.Equals("/jobs/", StringComparison.OrdinalIgnoreCase))
            return;

        var guide = page.GetByText("点击消息，可以直接跟招聘方聊天啦", new() { Exact = false }).First;
        var dismiss = page.GetByText("我知道了", new() { Exact = true });
        try
        {
            await guide.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 1500 }).WaitAsync(cancellationToken);
            if (await dismiss.CountAsync() == 1 && await guide.IsVisibleAsync())
                await dismiss.ClickAsync(new() { Timeout = 1000 }).WaitAsync(cancellationToken);
        }
        catch (TimeoutException) when (!cancellationToken.IsCancellationRequested)
        {
            // Optional onboarding may be absent or disappear on its own.
        }
    }

    public async Task<PlatformSearchPage> SearchAsync(string keyword, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = PlaywrightUtil.GetPageObject();
        var selectors = SearchSelectors.Load("zhilian");
        var keywordInput = page.GetByPlaceholder("搜索职位、公司", new() { Exact = true });
        var cardSelector = GetCardSelector(selectors);
        var fallbackSelector = selectors.GetProperty("fallbackResultItem").GetString();
        var baselineJobFingerprint = await GetZhilianJobLinkFingerprintAsync(page, cardSelector, fallbackSelector);
        var wasSameSearch = Uri.TryCreate(page.Url, UriKind.Absolute, out var initialSearchUri) &&
            IsExplicitZhilianSearch(initialSearchUri, keyword);
        await keywordInput.FillAsync(keyword);
        var searchButton = page.GetByRole(AriaRole.Button,
            new() { Name = "搜索", Exact = true });
        var routeConfirmed = false;
        var cardsChanged = false;
        var retryAfterSeconds = 0;
        void CheckSearchRateLimit(object? _, IResponse response)
        {
            if (response.Status != 429 || response.Request.ResourceType is not ("document" or "xhr" or "fetch") ||
                !Uri.TryCreate(response.Url, UriKind.Absolute, out var uri) || !IsHost("zhaopin.com", uri.Host))
                return;
            // 只在平台实际返回 HTTP 429 时报告限流。
            var seconds = response.Headers.TryGetValue("retry-after", out var raw) && int.TryParse(raw, out var parsed)
                ? Math.Max(1, parsed) : 30;
            Interlocked.Exchange(ref retryAfterSeconds, seconds);
        }
        page.Response += CheckSearchRateLimit;
        try
        {
            if (await searchButton.CountAsync() == 1 && await searchButton.First.IsVisibleAsync() && await searchButton.First.IsEnabledAsync())
                await searchButton.First.ClickAsync();
            else
                await keywordInput.PressAsync("Enter", new() { Timeout = 5000 });

            var waitUntil = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < waitUntil && Volatile.Read(ref retryAfterSeconds) == 0)
            {
                var fingerprint = await GetZhilianJobLinkFingerprintAsync(page, cardSelector, fallbackSelector);
                cardsChanged = !string.IsNullOrWhiteSpace(fingerprint) && fingerprint != "[]" && fingerprint != baselineJobFingerprint;
                if (Uri.TryCreate(page.Url, UriKind.Absolute, out var currentResultsUri) &&
                    IsHost("zhaopin.com", currentResultsUri.Host))
                {
                    routeConfirmed = currentResultsUri.AbsolutePath.StartsWith("/sou/", StringComparison.OrdinalIgnoreCase) ||
                        (currentResultsUri.AbsolutePath == "/jobs/" && (cardsChanged || wasSameSearch) &&
                            IsExplicitZhilianSearch(currentResultsUri, keyword));
                }
                if (routeConfirmed || cardsChanged) break;
                await Task.Delay(250, cancellationToken);
            }
        }
        finally { page.Response -= CheckSearchRateLimit; }
        return new(routeConfirmed, cardsChanged, Volatile.Read(ref retryAfterSeconds));
    }

    // 新版页面有时保持 /jobs/。用智联实际写入的搜索参数核对关键词。
    private static bool IsExplicitZhilianSearch(Uri uri, string keyword)
    {
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        return query["pageMode"] == "search" &&
            string.Equals(query["kw"]?.Trim(), keyword, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> GetZhilianJobLinkFingerprintAsync(IPage page, string cardSelector, string? fallbackSelector) =>
        await page.EvaluateAsync<string>("""
            ({ cardSelector, fallbackSelector }) => {
              const norm = value => (value || '').replace(/\s+/g, ' ').trim();
              const cards = Array.from(document.querySelectorAll(cardSelector));
              if (cards.length) return JSON.stringify(cards.map(card => [
                card.getAttribute('data-job-id') || card.getAttribute('data-id') || '', norm(card.innerText || card.textContent)
              ]));
              return JSON.stringify(Array.from(document.querySelectorAll(fallbackSelector))
                .map(a => [new URL(a.getAttribute('href'), location.href).href, norm(a.innerText || a.textContent)])
                .filter(([href, title]) => title && /^https?:$/.test(new URL(href).protocol)));
            }
            """, new { cardSelector, fallbackSelector });

    public Task<PlatformLocationSelection> SetLocationAsync(PlatformLocation requested, CancellationToken cancellationToken = default) =>
        ZhilianLocationPicker.SelectAsync(PlaywrightUtil.GetPageObject(), requested,
            SearchSelectors.LoadLocationPicker("zhilian"), cancellationToken);

    public PlatformRegionParameters GetRegionParameters() =>
        ZhilianLocationPicker.ReadParameters(PlaywrightUtil.GetPageObject().Url, SearchSelectors.LoadLocationPicker("zhilian"));

    public async Task<PlatformJobDetail?> GetJobDetailAsync(string jobUrl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(jobUrl, UriKind.Absolute, out var requested) || !IsJobDetailUrl(requested))
            return null;
        await PlaywrightUtil.InitAsync();
        var page = PlaywrightUtil.GetPageObject();
        await page.GotoAsync(jobUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        try
        {
            await page.Locator(".job-description__content, h3.summary-plane__title, button.a-button.job-detail-summary__apply, button:has-text('立即投递')")
                .First.WaitForAsync(new() { Timeout = 10000 });
        }
        catch (TimeoutException) { /* 页面可能使用新版描述区块，继续检查。 */ }

        if (!SameJobUrl(page.Url, jobUrl)) return null;
        // 标题可能先于 JD 渲染。只用当前岗位取得的非空描述覆盖已验证缓存。
        var description = "";
        for (var attempt = 0; attempt < 12; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fetched = await ReadDescriptionAsync(page);
            if (!string.IsNullOrWhiteSpace(fetched) && SameJobUrl(page.Url, jobUrl))
            {
                description = fetched;
                break;
            }
            await Task.Delay(250, cancellationToken);
        }

        var detail = new PlatformJobDetail(await ReadTextAsync(page, "h3.summary-plane__title"), await ReadTextAsync(page, "a.company__title"),
            await ReadTextAsync(page, "span.summary-plane__salary"), await ReadTextAsync(page, "ul.summary-plane__info"), description,
            await (await GetApplyButtonAsync(page)).CountAsync() == 1);
        return SameJobUrl(page.Url, jobUrl) ? detail : null;
    }

    private static async Task<string> ReadTextAsync(IPage page, string selector)
    {
        try { var locator = page.Locator(selector).First; return await locator.IsVisibleAsync() ? (await locator.InnerTextAsync()).Trim() : ""; }
        catch (TimeoutException) { return ""; }
        catch (PlaywrightException) { return ""; }
    }

    // CLI 的独立详情页和 WPF 任务读取 JD 时使用相同的提取规则。
    internal static async Task<string> ReadDescriptionAsync(IPage page)
    {
        var fetched = await ReadTextAsync(page, ".job-description__content:visible, .describtion__detail-content:visible, .description__detail-content:visible");
        if (string.IsNullOrWhiteSpace(fetched))
            fetched = await page.EvaluateAsync<string>("""
                () => {
                  // 独立详情布局的标题可能嵌在单独一层。用相邻的明确区块标题划定 JD。
                  const labels = [...document.querySelectorAll('h1,h2,h3,h4,h5,div,p,span,strong')]
                    .filter(el => el.childElementCount === 0 && el.getClientRects().length);
                  const start = labels.findIndex(el => el.innerText?.trim() === '职位描述');
                  if (start < 0) return '';
                  const heading = labels[start];
                  const end = labels.slice(start + 1).find(el => /^(工作地点|公司信息|工商信息|相似职位)$/.test(el.innerText?.trim()));
                  // 仅拼接可见内容，并且排除标题所在的节点。
                  if (end) {
                    const range = document.createRange();
                    range.setStartAfter(heading);
                    range.setEndBefore(end);
                    const content = document.createElement('div');
                    content.append(range.cloneContents());
                    content.querySelectorAll('script,style,[hidden],[aria-hidden=true]').forEach(el => el.remove());
                    return (content.textContent || '').trim().slice(0, 12000);
                  }
                  const next = heading.nextElementSibling || heading.parentElement?.nextElementSibling;
                  return next?.innerText?.trim().slice(0, 12000) || '';
                }
                """);
        return fetched;
    }

    public async Task<PlatformApplicationTarget?> PrepareApplicationAsync(
        string jobUrl, string cardText, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(jobUrl, UriKind.Absolute, out var uri) || !IsJobDetailUrl(uri)) return null;
        var page = PlaywrightUtil.GetPageObject();
        var target = await PrepareTargetAsync(page, jobUrl, cardText, cancellationToken);
        if (target is not { } selected) return null;
        return new(new Uri(page.Url).GetLeftPart(UriPartial.Path), await page.TitleAsync(),
            (await selected.Button.First.InnerTextAsync()).Trim(), selected.Surface);
    }

    public async Task<PlatformApplicationVerification> VerifyApplicationAsync(
        string jobUrl, PlatformApplicationTarget prepared, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = PlaywrightUtil.GetPageObject();
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Path) != prepared.PageUrl)
            return new("FORM_CHANGED");

        // 提交时只验证审核过的入口，不跳页或重新选择岗位。
        var button = prepared.Surface switch
        {
            "list_panel" => await GetVerifiedZhilianPanelButtonAsync(page, jobUrl),
            "detail_page" when SameJobUrl(page.Url, jobUrl) => await GetApplyButtonAsync(page),
            _ => null
        };
        if (button == null || await button.CountAsync() != 1 || !await button.First.IsEnabledAsync() ||
            (await button.First.InnerTextAsync()).Trim() != prepared.ButtonText ||
            await page.TitleAsync() != prepared.PageTitle)
            return new("FORM_CHANGED");

        if (await ZhilianSubmissionFeedback.ReadVisibleSuccessAsync(page) != null)
            return new("RECEIPT_ALREADY_VISIBLE");

        return new(null, new VerifiedZhilianApplication(page, button.First));
    }

    private sealed class VerifiedZhilianApplication(IPage page, ILocator button) : IVerifiedPlatformApplication
    {
        private int _started;

        public async Task<string?> SubmitOnceAsync()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0)
                throw new InvalidOperationException("同一个已核对的投递入口只能执行一次。");
            var previousPages = page.Context.Pages.ToHashSet();
            try { await button.ClickAsync(); }
            catch (PlaywrightException) { /* 点击可能已生效，继续核对回执。 */ }
            catch (TimeoutException) { /* 点击可能已生效，继续核对回执。 */ }

            var receipt = await ZhilianSubmissionFeedback.WaitForSuccessAsync(page, previousPages);
            return receipt?.Text;
        }
    }

    private static async Task<(ILocator Button, string Surface)?> PrepareTargetAsync(
        IPage page, string jobUrl, string cardText, CancellationToken cancellationToken)
    {
        if (await GetVerifiedZhilianPanelButtonAsync(page, jobUrl) is { } selected)
            return (selected, "list_panel");

        var selectors = SearchSelectors.Load("zhilian");
        var listSelector = selectors.GetProperty("resultContainer").GetString();
        var itemSelector = selectors.GetProperty("resultItem").GetString();
        var cards = page.Locator($"{listSelector} {itemSelector}");
        if (!string.IsNullOrWhiteSpace(cardText))
        {
            // 文本仅用于定位候选卡片，投递身份必须由右侧面板的独立岗位链接确认。
            var candidates = new List<ILocator>();
            foreach (var card in await cards.AllAsync())
            {
                var matches = await card.EvaluateAsync<bool>("""
                    (element, expected) => (element.innerText || element.textContent || '')
                      .replace(/\s+/g, ' ').trim().slice(0, 1200) === expected
                    """, cardText);
                if (matches && await card.IsVisibleAsync())
                    candidates.Add(card);
            }

            if (candidates.Count == 1)
            {
                await candidates[0].ClickAsync(new() { Timeout = 5000 });
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    if (await GetVerifiedZhilianPanelButtonAsync(page, jobUrl) is { } panel)
                        return (panel, "list_panel");
                    await Task.Delay(250, cancellationToken);
                }
            }
        }

        // 旧结果页或证据不足时使用已知岗位链接。跳转后重新核对 URL 和按钮。
        if (!SameJobUrl(page.Url, jobUrl))
            await page.GotoAsync(jobUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (!SameJobUrl(page.Url, jobUrl))
            return null;

        var button = await GetApplyButtonAsync(page);
        try { await button.First.WaitForAsync(new() { Timeout = 5000 }); }
        catch (TimeoutException) { return null; }
        return await button.CountAsync() == 1 && await button.First.IsEnabledAsync() ? (button, "detail_page") : null;
    }

    /// <summary>从同一个右侧面板读取岗位链接和投递按钮，避免用整个页面的链接或按钮推断。</summary>
    private static async Task<ILocator?> GetVerifiedZhilianPanelButtonAsync(
        IPage page, string jobUrl)
    {
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var pageUri) ||
            !IsHost("zhaopin.com", pageUri.Host) || IsJobDetailUrl(pageUri))
            return null;

        var selectors = SearchSelectors.Load("zhilian");
        var listSelector = selectors.GetProperty("resultContainer").GetString()!;
        var list = page.Locator(listSelector);
        var description = page.Locator(".job-description__content:visible");
        if (await list.CountAsync() != 1 || await description.CountAsync() != 1)
            return null;

        var panel = description;
        for (var depth = 0; depth < 7; depth++)
        {
            // 到达包含搜索列表的祖先后，已超出右侧详情面板的范围。
            if (await panel.Locator(listSelector).CountAsync() != 0)
                return null;
            var button = panel.Locator("button.a-button.job-detail-summary__apply:visible, button:has-text('立即投递'):visible");
            var urls = await panel.Locator("a[href*='/jobdetail/'],a[href*='/job_detail/']")
                .EvaluateAllAsync<string[]>("links => links.map(link => link.href)");
            if (await button.CountAsync() == 1 && urls.Length != 0 && urls.All(url => SameJobUrl(url, jobUrl)))
                return await button.First.IsEnabledAsync() ? button : null;

            panel = panel.Locator("xpath=..");
            if (await panel.CountAsync() != 1)
                return null;
        }

        return null;
    }

    internal static async Task<ILocator> GetApplyButtonAsync(IPage page)
    {
        var button = page.Locator("button.a-button.job-detail-summary__apply:visible");
        return await button.CountAsync() > 0 ? button : page.Locator("button:has-text('立即投递'):visible");
    }

    internal static bool IsJobDetailUrl(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && IsHost("zhaopin.com", uri.Host) &&
        System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath, @"(?:^|/)(?:jobdetail|job_detail)/",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static bool SameJobUrl(string left, string right) =>
        Uri.TryCreate(left, UriKind.Absolute, out var a) && Uri.TryCreate(right, UriKind.Absolute, out var b) &&
        IsJobDetailUrl(a) && IsJobDetailUrl(b) && a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase) &&
        a.AbsolutePath.Equals(b.AbsolutePath, StringComparison.OrdinalIgnoreCase);
}
