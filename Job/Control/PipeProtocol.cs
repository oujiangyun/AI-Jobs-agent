using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace JobsManage.Control;

/// <summary>Constants shared by the WPF control host and the local CLI client.</summary>
public static class PipeProtocol
{
    public const string SchemaVersion = "1.0";

    // CLI 离线发现和 WPF 在线查询共用操作列表。
    public static IReadOnlyList<string> Operations { get; } = Array.AsReadOnly(new[]
    {
        "app.capabilities", "app.status", "health.check", "browser.status", "browser.window.status", "browser.open",
        "browser.snapshot", "browser.close", "auth.status", "auth.login.start", "jobs.location.set",
        "jobs.search", "jobs.detail", "jobs.match", "application.decide", "application.prepare",
        "application.status", "application.waitForDecision", "application.cancel", "application.submit"
    });

    public static string GetCurrentUserPipeName()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WPF 控制通道仅支持 Windows。");
        var sid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("当前 Windows 用户 SID 不可用。");
        var suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..20].ToLowerInvariant();
        return $"ai-jobs-agent-v1-{suffix}";
    }
}
