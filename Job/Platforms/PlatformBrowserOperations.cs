using JobsManage.Interfaces;
using JobsManage.Utils;
using Microsoft.Playwright;

namespace JobsManage.Platforms;

/// <summary>通过当前进程共享的浏览器检查平台会话，实例不持有页面。</summary>
internal class PlatformBrowserOperations(Func<PlatformBrowserSite> getSite) : IJobPlatformBrowserOperations
{
    public PlatformBrowserSite Site => getSite();

    public Task<string> GetAuthStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return PlaywrightUtil.IsReady ? ReadAuthAsync(PlaywrightUtil.GetPageObject(), Site) :
            Task.FromResult("BROWSER_NOT_READY");
    }

    public static bool IsHost(string expected, string actual) =>
        actual.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
        actual.EndsWith("." + expected, StringComparison.OrdinalIgnoreCase);

    internal static async Task<string> ReadAuthAsync(IPage page, PlatformBrowserSite platform)
    {
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out var uri) || !IsHost(platform.Host, uri.Host)) return "NEEDS_LOGIN";
        if (await PlaywrightUtil.CheckLoginStatus(page, platform.Host, platform.AuthSelector)) return "AUTHENTICATED";
        if (platform.Host.Equals("zhaopin.com", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                // The current Zhaopin header combines several account links into
                // shared text nodes, so exact GetByText matches can miss a live login.
                var accountEvidence = await page.EvaluateAsync<bool>("""
                    () => {
                      const text = document.body?.innerText || '';
                      return text.includes('个人中心') && text.includes('账号注销') &&
                             text.includes('退出');
                    }
                    """);
                if (accountEvidence) return "AUTHENTICATED";
            }
            catch (PlaywrightException) { }
        }
        if (platform.Host.Equals("yupao.com", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return await YupaoPlatform.RequiresLoginAsync(page, uri) ? "NEEDS_LOGIN" : "UNKNOWN";
            }
            catch (PlaywrightException) { return "UNKNOWN"; }
        }
        if (uri.AbsolutePath.Contains("login", StringComparison.OrdinalIgnoreCase) ||
            uri.AbsolutePath.Contains("auth", StringComparison.OrdinalIgnoreCase)) return "NEEDS_LOGIN";
        try
        {
            if (await page.GetByText("登录/注册", new Microsoft.Playwright.PageGetByTextOptions { Exact = true }).First.IsVisibleAsync())
                return "NEEDS_LOGIN";
        }
        catch (PlaywrightException) { }
        return "UNKNOWN";
    }
}
