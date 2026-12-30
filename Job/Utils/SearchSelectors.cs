using System.IO;
using System.Text.Json;

namespace JobsManage.Utils;

public static class SearchSelectors
{
    public static JsonElement Load(string platform) => LoadSection(platform, "search");

    // 各平台可以独立配置地区弹窗，搜索字段与登录标志不受影响。
    public static JsonElement LoadLocationPicker(string platform) => LoadSection(platform, "locationPicker");

    public static string LoadLoginIndicator(string platform)
    {
        var login = LoadSection(platform, "login");
        var selector = login.GetProperty("authenticatedIndicator").GetString();
        return !string.IsNullOrWhiteSpace(selector)
            ? selector
            : throw new InvalidDataException($"Missing login selector for {platform}.");
    }

    internal static JsonElement LoadSection(string platform, string section)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "BrowserSelectors", platform + ".json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1 ||
            root.GetProperty("platform").GetString() != platform)
            throw new InvalidDataException($"Invalid search selector configuration for {platform}.");

        return root.GetProperty(section).Clone();
    }
}
