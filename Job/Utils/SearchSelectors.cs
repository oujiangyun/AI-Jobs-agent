using System.IO;
using System.Text.Json;

namespace JobsManage.Utils;

public static class SearchSelectors
{
    public static JsonElement Load(string platform) => LoadSection(platform, "search");

    public static string LoadLoginIndicator(string platform)
    {
        var login = LoadSection(platform, "login");
        var selector = login.GetProperty("authenticatedIndicator").GetString();
        return !string.IsNullOrWhiteSpace(selector)
            ? selector
            : throw new InvalidDataException($"Missing login selector for {platform}.");
    }

    private static JsonElement LoadSection(string platform, string section)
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
