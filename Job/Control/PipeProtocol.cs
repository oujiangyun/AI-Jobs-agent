using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace JobsManage.Control;

/// <summary>Constants shared by the WPF control host and the local CLI client.</summary>
public static class PipeProtocol
{
    public const string SchemaVersion = "1.0";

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
