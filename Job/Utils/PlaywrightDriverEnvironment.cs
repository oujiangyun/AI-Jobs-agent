using System;
using System.Text.RegularExpressions;

namespace JobsManage.Utils;

/// <summary>
/// Playwright 1.55 ships Node 22.18, which rejects --use-env-proxy in NODE_OPTIONS.
/// Only change this application's inherited environment; never change Windows user/machine settings.
/// </summary>
public static class PlaywrightDriverEnvironment
{
    public static bool Configure()
    {
        var options = Environment.GetEnvironmentVariable("NODE_OPTIONS");
        if (string.IsNullOrWhiteSpace(options)) return false;

        const string incompatibleOption = "(?<!\\S)(?:--use-env-proxy|\"--use-env-proxy\"|'--use-env-proxy')(?!\\S)";
        if (!Regex.IsMatch(options, incompatibleOption)) return false;
        var compatible = Regex.Replace(options, incompatibleOption, string.Empty).Trim();

        Environment.SetEnvironmentVariable("NODE_OPTIONS",
            compatible.Length == 0 ? null : compatible, EnvironmentVariableTarget.Process);
        return true;
    }
}
