using Microsoft.Playwright;

namespace JobsManage.Utils;

/// <summary>读取本次智联投递产生的明确网页回执。</summary>
public static class ZhilianSubmissionFeedback
{
    private const string SuccessTitle = "div.deliver-greeting-modal__box h3.deliver-greeting-modal__title";
    private const string LegacyTitles = "span.deliver-dialog__box__title, div.apply-success, [class*='deliver-dialog'] [class*='title']";
    private const string ExplicitReceipt = "已向对方发送简历和打招呼语";

    public static IEnumerable<IPage> GetResultPages(IPage source, IReadOnlySet<IPage> previousPages) =>
        source.Context.Pages.Where(page => !page.IsClosed && (page == source || !previousPages.Contains(page)));

    public static async Task<(IPage Page, string Text)?> WaitForSuccessAsync(IPage source, IReadOnlySet<IPage> previousPages)
    {
        // 只检查提交页和提交后新开的标签页，避免读取其他岗位留下的成功提示。
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(8))
        {
            foreach (var page in GetResultPages(source, previousPages))
            {
                try
                {
                    if (await ReadVisibleSuccessAsync(page) is { } text)
                        return (page, text);
                }
                catch (PlaywrightException)
                {
                    // 标签页可能在读取时跳转或关闭，继续等待本次操作的回执。
                }
                catch (TimeoutException)
                {
                    // 弹窗可能在读取时重新渲染，下一轮再检查。
                }
            }

            // 点击后继续核对回执，避免把已发出的申请当作可重试的失败。
            await Task.Delay(150);
        }

        return null;
    }

    public static async Task<string?> ReadVisibleSuccessAsync(IPage page)
    {
        // 页面快照可能包含隐藏模板。只有可见的明确回执或已知弹窗标题才算证据。
        var titles = page.Locator($"{SuccessTitle}, {LegacyTitles}")
            .Or(page.GetByText(ExplicitReceipt, new() { Exact = true }));
        foreach (var title in await titles.AllAsync())
        {
            if (!await title.IsVisibleAsync() ||
                await title.Locator("xpath=ancestor-or-self::*[@aria-hidden='true' or @inert]").CountAsync() != 0)
                continue;
            var text = (await title.InnerTextAsync(new() { Timeout = 250 })).Trim();
            if (text.Contains(ExplicitReceipt, StringComparison.Ordinal) || text is "投递成功" or "申请成功" or "已投递")
                return text;
        }
        return null;
    }
}
