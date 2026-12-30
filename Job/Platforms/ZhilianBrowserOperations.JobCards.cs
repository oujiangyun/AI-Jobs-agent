using JobsManage.Interfaces;
using JobsManage.Utils;
using Microsoft.Playwright;
using System.Text.Json;

namespace JobsManage.Platforms;

internal sealed partial class ZhilianBrowserOperations
{
    public async Task<PlatformJobCards> ReadJobCardsAsync(int maxResults, bool includeDescriptions,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = PlaywrightUtil.GetPageObject();
        var selectors = SearchSelectors.Load("zhilian");
        var cardSelector = GetCardSelector(selectors);
        var fallbackSelector = selectors.GetProperty("fallbackResultItem").GetString()!;
        var failures = new Dictionary<string, int>(StringComparer.Ordinal);
        try { await page.Locator($"{cardSelector}, {fallbackSelector}").First.WaitForAsync(new() { Timeout = 8000 }); }
        catch (TimeoutException) { /* 可能是空结果，交给上层判断页面状态。 */ }

        if (includeDescriptions && !await TryDismissMessageGuideAsync(page))
            return new([], 0, failures, "MESSAGE_GUIDE_BLOCKING_SEARCH");

        var cards = await ReadCardSummariesAsync(page, maxResults, selectors, cardSelector, fallbackSelector);
        var modernCount = Math.Min(await page.Locator(cardSelector).CountAsync(), maxResults);
        if (!includeDescriptions || modernCount == 0)
            return new(cards, 0, failures);

        var expanded = new List<PlatformJobCard>(cards.Length);
        var panel = selectors.GetProperty("detailPanel");
        foreach (var card in cards)
        {
            var resolved = await ReadLinkedCardAsync(page, card, cardSelector, panel, allowUnlinked: true, cancellationToken);
            if (resolved.Error is { } error)
                failures[error] = failures.GetValueOrDefault(error) + 1;
            if (resolved.Card != null) expanded.Add(resolved.Card);
        }

        var unresolvedCount = modernCount - expanded.Count(card => card.Url.Length > 0);
        return expanded.Count > 0
            ? new(expanded, unresolvedCount, failures)
            : new(cards, unresolvedCount, failures, "JOB_DETAIL_LINK_NOT_FOUND");
    }

    public async Task<PlatformJobCard?> ResolveJobCardAsync(PlatformJobCard card, CancellationToken cancellationToken = default)
    {
        var selectors = SearchSelectors.Load("zhilian");
        var result = await ReadLinkedCardAsync(PlaywrightUtil.GetPageObject(), card, GetCardSelector(selectors),
            selectors.GetProperty("detailPanel"), allowUnlinked: false, cancellationToken);
        return result.Card is { Url.Length: > 0 } resolved ? resolved : null;
    }

    private static string GetCardSelector(JsonElement config) =>
        $"{config.GetProperty("resultContainer").GetString()} {config.GetProperty("resultItem").GetString()}";

    // 两种模式先读取相同的卡片快照。完整模式随后只补充已核对的详情。
    private static async Task<PlatformJobCard[]> ReadCardSummariesAsync(IPage page, int maxResults,
        JsonElement selectors, string cardSelector, string fallbackSelector)
    {
        var result = await page.EvaluateAsync<JsonElement>("""
            ({ maxResults, selectorsJson, cardSelector, fallbackSelector }) => {
              const { fields, fallbackFields } = JSON.parse(selectorsJson);
              const norm = value => (value || '').replace(/\s+/g, ' ').trim();
              const textOf = node => node?.innerText || node?.textContent || '';
              const firstText = (root, selectors = []) =>
                selectors.map(selector => norm(textOf(root.querySelector(selector)))).find(Boolean) || '';
              const safeUrl = candidates => {
                for (const raw of candidates.filter(Boolean)) {
                  try {
                    const url = new URL(raw, location.href);
                    if (url.protocol === 'https:' && /(^|\.)zhaopin\.com$/i.test(url.hostname)
                        && /\/(jobdetail|job_detail)\//i.test(url.pathname)) return url.href;
                  } catch {}
                }
                return '';
              };
              const parse = (card, selectors, url, index) => {
                const lines = textOf(card).split(/\n+/).map(norm).filter(Boolean);
                const salary = firstText(card, selectors.salary);
                const title = [firstText(card, selectors.title), ...lines].find(value =>
                  value && value !== salary && !value.startsWith('查看') &&
                  !/^\d+(?:\.\d+)?(?:[-–]\d+(?:\.\d+)?)?(?:万|元|[kK])(?:[·/].*)?$/.test(value)) || '';
                return { title, salary, url, index, text: norm(textOf(card)).slice(0, 1200),
                  company: firstText(card, selectors.company), location: firstText(card, selectors.location),
                  tags: firstText(card, selectors.tags) };
              };
              const cards = [...document.querySelectorAll(cardSelector)];
              if (cards.length) return cards.slice(0, maxResults).map((card, index) => {
                const links = [...card.querySelectorAll(fields.link.join(','))].map(a => a.getAttribute('href'));
                for (const node of [card, ...card.querySelectorAll('[data-url],[data-href],[data-job-url]')])
                  links.push(node.dataset.url, node.dataset.href, node.dataset.jobUrl);
                return parse(card, fields, safeUrl(links), index);
              }).filter(card => card.title && card.title.length <= 160);

              const seen = new Set();
              const legacy = [];
              for (const anchor of document.querySelectorAll(fallbackSelector)) {
                const url = safeUrl([anchor.getAttribute('href')]);
                if (!url || seen.has(url)) continue;
                seen.add(url);
                let node = anchor, card = anchor;
                const anchorTitleLength = norm(textOf(anchor)).length;
                for (let depth = 0; depth < 7 && node.parentElement; depth++) {
                  node = node.parentElement;
                  const length = norm(textOf(node)).length;
                  if (length > 1800) break;
                  if (length >= anchorTitleLength + 20) card = node;
                }
                const parsed = parse(card, fallbackFields, url, null);
                if (parsed.title) legacy.push(parsed);
                if (legacy.length >= maxResults) break;
              }
              return legacy;
            }
            """, new { maxResults, selectorsJson = selectors.GetRawText(), cardSelector, fallbackSelector });
        return result.Deserialize<PlatformJobCard[]>(JsonSerializerOptions.Web) ?? [];
    }

    private static async Task<(PlatformJobCard? Card, string? Error)> ReadLinkedCardAsync(IPage page, PlatformJobCard card,
        string cardSelector, JsonElement panel, bool allowUnlinked, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (card.Index is not int index || card.Text.Length == 0) return (null, "card_missing");
        var target = page.Locator(cardSelector).Nth(index);
        var stage = "read_card";
        var description = panel.GetProperty("description").GetString()!;
        var titleSelector = panel.GetProperty("title").GetString()!;
        var links = panel.GetProperty("link").GetString()!;
        try
        {
            var sameCard = await target.EvaluateAsync<bool>("""
                (node, expected) => (node.innerText || node.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 1200) === expected
                """, card.Text, new() { Timeout = 2000 });
            if (!sameCard) return (null, "card_changed");

            var previousUrl = await ReadPanelJobUrlAsync(page, description, links);
            var previousDescription = await ReadPanelDescriptionAsync(page, description);
            var sameTitleCount = await page.Locator(cardSelector).GetByText(card.Title, new() { Exact = true }).CountAsync();
            var alreadySelected = previousUrl.Length > 0 && (card.Url.Length > 0
                ? SameJobUrl(card.Url, previousUrl) : sameTitleCount == 1) &&
                await HasSelectedJobTitleAsync(page, titleSelector, card.Title);
            if (!alreadySelected)
            {
                stage = "click_card";
                var title = target.GetByText(card.Title, new() { Exact = true });
                var clickTarget = await title.CountAsync() == 1 && await title.IsVisibleAsync() ? title : target;
                await clickTarget.ScrollIntoViewIfNeededAsync(new() { Timeout = 1500 });
                await clickTarget.ClickAsync(new() { Timeout = 2500 });
            }

            stage = "read_detail";
            for (var attempt = 0; attempt < 12; attempt++)
            {
                var url = await ReadPanelJobUrlAsync(page, description, links);
                if (url.Length > 0 && (card.Url.Length > 0 ? SameJobUrl(card.Url, url) :
                        alreadySelected || !SameJobUrl(previousUrl, url)) &&
                    await HasSelectedJobTitleAsync(page, titleSelector, card.Title))
                    return (card with { Url = url, Description = await ReadPanelDescriptionAsync(page, description) }, null);
                await Task.Delay(250, cancellationToken);
            }

            if (allowUnlinked && card.Url.Length > 0)
                return (card, "panel_identity_missing");
            var unlinked = await ReadPanelDescriptionAsync(page, description);
            if (allowUnlinked && unlinked.Length > 0 && unlinked != previousDescription &&
                await HasSelectedJobTitleAsync(page, titleSelector, card.Title))
                return (card with { Description = unlinked }, "panel_identity_missing");
            return (null, "panel_identity_missing");
        }
        catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
        {
            // 卡片已经独立解析出可信链接时，可以保留摘要；否则等待调用方重搜。
            return (allowUnlinked && card.Url.Length > 0 ? card : null, $"{stage}:{ex.GetType().Name}");
        }
    }

    private static Task<string> ReadPanelDescriptionAsync(IPage page, string selector) =>
        page.EvaluateAsync<string>("""selector => (document.querySelector(selector)?.innerText || '').replace(/\s+/g, ' ').trim().slice(0, 6000)""", selector);

    private static Task<bool> HasSelectedJobTitleAsync(IPage page, string selector, string expected) =>
        page.EvaluateAsync<bool>("""
            ({ selector, expected }) => {
              const norm = value => (value || '').replace(/\s+/g, ' ').trim();
              return [...document.querySelectorAll(selector)].some(node =>
                node.getClientRects().length > 0 && norm(node.innerText) === norm(expected));
            }
            """, new { selector, expected });

    private static async Task<string> ReadPanelJobUrlAsync(IPage page, string description, string links)
    {
        var candidates = await page.EvaluateAsync<string[]>("""
            ({ description, links }) => {
              const detail = document.querySelector(description);
              return [detail, detail?.parentElement, document].flatMap(root =>
                root ? [...root.querySelectorAll(links)].map(anchor => anchor.href).filter(Boolean) : []);
            }
            """, new { description, links });
        return candidates.FirstOrDefault(link => Uri.TryCreate(link, UriKind.Absolute, out var uri) && IsJobDetailUrl(uri)) ?? "";
    }

    private static async Task<bool> TryDismissMessageGuideAsync(IPage page)
    {
        var mask = page.Locator(".im-message-entry-guide__mask:visible");
        var count = await mask.CountAsync();
        if (count == 0) return true;
        if (count != 1 || await mask.Locator("xpath=..").Locator("img.im-message-entry-guide__img:visible").CountAsync() != 1)
            return false;
        try
        {
            // 只关闭已识别的引导遮罩，避免点到其下方的业务按钮。
            await mask.ClickAsync(new() { Position = new() { X = 12, Y = 12 }, Timeout = 1500 });
            await mask.WaitForAsync(new() { State = WaitForSelectorState.Hidden, Timeout = 2000 });
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or PlaywrightException) { return false; }
    }
}
