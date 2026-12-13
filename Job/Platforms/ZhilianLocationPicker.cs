using JobsManage.Interfaces;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using JobsManage.Enums;
using Microsoft.Playwright;

namespace JobsManage.Platforms;

/// <summary>用智联当前地区弹窗选择城市和区县，并读取提交后的筛选标签。</summary>
internal static class ZhilianLocationPicker
{
    public static async Task<PlatformLocationSelection> SelectAsync(
        IPage page, PlatformLocation requested, JsonElement selectors, CancellationToken cancellationToken)
    {
        var first = await SelectOnceAsync(page, requested, selectors, cancellationToken);
        if (first.Actual != null) return first;

        // 刷新当前搜索页以清理残留地区弹窗。仅重试地区操作，不发起关键词搜索。
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 8000 });
            var second = await SelectOnceAsync(page, requested, selectors, cancellationToken);
            return second with { InitialFailureStage = first.FailureStage };
        }
        catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
        {
            return new(null, "recover_picker", InitialFailureStage: first.FailureStage);
        }
    }

    private static async Task<PlatformLocationSelection> SelectOnceAsync(
        IPage page, PlatformLocation requested, JsonElement selectors, CancellationToken cancellationToken)
    {
        // 每次搜索加载同一份配置快照。弹窗选项用具体地名匹配，避免定位到背后的岗位列表。
        var trigger = page.Locator(selectors.GetProperty("trigger").GetString()!);
        var label = page.Locator(selectors.GetProperty("selectedLabel").GetString()!);
        var dialog = page.Locator(selectors.GetProperty("dialog").GetString()!);
        var cascader = dialog.Locator(selectors.GetProperty("cascaderOptions").GetString()!);
        var districtOptions = dialog.Locator(selectors.GetProperty("districtOption").GetString()!);
        var cityCode = ZhilianEnumsExtensions.GetCityCodeByName(requested.City);
        var stage = "open_picker";

        try
        {
            var before = ReadParameters(page.Url, selectors);
            // 部分广州搜索页缺少 re 时只渲染搜索输入。先加载智联的不限区县状态，再操作弹窗。
            if (cityCode != "0" && before.DistrictCode == null &&
                (before.CityCode == cityCode || before.CityCode == null) &&
                new Uri(page.Url) is { AbsolutePath: "/jobs/" } current)
            {
                stage = "initialize_picker";
                var query = HttpUtility.ParseQueryString(current.Query);
                query["pageMode"] = "search";
                query[selectors.GetProperty("cityQueryParameter").GetString()!] = cityCode;
                query[selectors.GetProperty("districtQueryParameter").GetString()!] = "0";
                var neutral = new UriBuilder(current) { Query = query.ToString() };
                await page.GotoAsync(neutral.Uri.AbsoluteUri, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 8000 });
                before = ReadParameters(page.Url, selectors);
            }
            var cityConfirmed = cityCode != "0" && before.CityCode == cityCode;
            if (RouteMatches(before, requested, cityCode) && await MatchesSelectionAsync(label, requested, cityConfirmed))
                return new(requested, null, before);

            stage = "open_picker";
            if (!await OpenAsync(trigger, dialog))
                return new(null, "open_picker");

            // 省、市共用级联列表；每个地名必须在当前弹窗里唯一可见。
            var districtOption = requested.District == null ? null :
                districtOptions.Filter(new() { HasTextRegex = OptionName(requested.District) });
            if (!cityConfirmed || districtOption == null || !await IsUniqueVisibleAsync(districtOption))
            {
                var cityOption = cascader.GetByText(OptionName(requested.City)).Locator("visible=true");
                if (!await IsUniqueVisibleAsync(cityOption) &&
                    selectors.GetProperty("cityProvinces").TryGetProperty(requested.City, out var province))
                {
                    stage = "select_province";
                    if (!await ClickOptionAsync(cascader.GetByText(OptionName(province.GetString()!)).Locator("visible=true"), cancellationToken))
                        return new(null, "select_province");
                }
                stage = "select_city";
                if (!await ClickOptionAsync(cityOption, cancellationToken))
                    return new(null, "select_city");
            }

            if (districtOption != null)
            {
                stage = "open_district_picker";
                if (!await OpenAsync(trigger, dialog))
                    return new(null, "open_district_picker");
                stage = "select_district";
                if (!await ClickOptionAsync(districtOption.Locator("visible=true"), cancellationToken))
                    return new(null, "select_district");
            }

            stage = "verify_selection";
            for (var attempt = 0; attempt < 8; attempt++)
            {
                // 同时核对标签和 URL。切换区县时，旧区县代码不能作为新选择的凭据。
                var actual = ReadParameters(page.Url, selectors);
                if (await dialog.CountAsync() == 0 && RouteMatches(actual, requested, cityCode) &&
                    (districtOption == null || actual != before) &&
                    await MatchesSelectionAsync(label, requested, actual.CityCode == cityCode))
                    return new(requested, null, actual);
                await Task.Delay(200, cancellationToken);
            }
            return new(null, "verify_selection");
        }
        catch (TimeoutException)
        {
            return new(null, stage + "_timeout");
        }
        catch (PlaywrightException)
        {
            return new(null, stage + "_unavailable");
        }
    }

    // CLI 只回传数字地区参数，避免输出 URL 中与地区无关的查询值。
    public static PlatformRegionParameters ReadParameters(string url, JsonElement selectors)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return new(null, null);
        var query = HttpUtility.ParseQueryString(uri.Query);
        string? ReadCode(string key)
        {
            var value = query[selectors.GetProperty(key).GetString()!];
            return value is { Length: > 0 } && value.All(char.IsAsciiDigit) ? value : null;
        }
        return new(ReadCode("cityQueryParameter"), ReadCode("districtQueryParameter"));
    }

    private static bool RouteMatches(PlatformRegionParameters route, PlatformLocation location, string cityCode) =>
        route.CityCode is not (null or "0") && (cityCode == "0" || route.CityCode == cityCode) &&
        (location.District == null ? route.DistrictCode is null or "0" : route.DistrictCode is not (null or "0"));

    private static Regex OptionName(string value) => new($@"^\s*{Regex.Escape(value)}[省市区县]?\s*$");

    private static async Task<bool> OpenAsync(ILocator trigger, ILocator dialog)
    {
        if (await IsUniqueVisibleAsync(dialog)) return true;
        if (!await IsUniqueVisibleAsync(trigger)) return false;

        await trigger.ClickAsync(new() { Timeout = 1800 });
        await dialog.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 1800 });
        return await IsUniqueVisibleAsync(dialog);
    }

    private static async Task<bool> ClickOptionAsync(ILocator option, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 8 && !await IsUniqueVisibleAsync(option); attempt++)
            await Task.Delay(200, cancellationToken);

        if (!await IsUniqueVisibleAsync(option)) return false;
        await option.ClickAsync(new() { Timeout = 1800 });
        return true;
    }

    private static async Task<bool> MatchesSelectionAsync(ILocator trigger, PlatformLocation requested, bool cityConfirmed = false)
    {
        if (!await IsUniqueVisibleAsync(trigger))
            return false;

        var label = await trigger.InnerTextAsync(new() { Timeout = 1200 });
        var tokens = Regex.Split(label.Trim(), @"[\s,/、·\-]+").Select(token => token.TrimEnd('市', '区', '县'));
        var selected = tokens.ToHashSet(StringComparer.Ordinal);
        if (requested.District == null)
            return selected.SetEquals(new[] { requested.City });

        return selected.SetEquals(new[] { requested.City, requested.District }) ||
               (cityConfirmed && selected.SetEquals(new[] { requested.District }));
    }

    private static async Task<bool> IsUniqueVisibleAsync(ILocator locator) =>
        await locator.CountAsync() == 1 && await locator.IsVisibleAsync();
}
