using JobsManage.Interfaces;
using JobsManage.Utils;
using Microsoft.Playwright;

namespace JobsManage.Platforms;

/// <summary>鱼泡直聘的 WPF 浏览器登录会话入口。搜索和申请动作待按真实页面核验后接入。</summary>
public static class YupaoPlatform
{
    public static IJobPlatformBrowserOperations Browser { get; } = new PlatformBrowserOperations(() =>
        new("yupao.com", "https://www.yupao.com/web/login/", "https://www.yupao.com/",
            "Data/yupao_cookie.json",
            SearchSelectors.LoadLoginIndicator("yupao"),
            "鱼泡直聘"));

    internal static async Task<bool> RequiresLoginAsync(IPage page, Uri uri)
    {
        if (uri.AbsolutePath.StartsWith("/web/login", StringComparison.OrdinalIgnoreCase))
            return true;

        var login = SearchSelectors.LoadSection("yupao", "login");
        var selector = login.GetProperty("unauthenticatedIndicator").GetString();
        if (string.IsNullOrWhiteSpace(selector))
            throw new System.IO.InvalidDataException("鱼泡未配置未登录标志。");

        return await page.Locator(selector).Filter(new() { Visible = true }).CountAsync() > 0;
    }
}

