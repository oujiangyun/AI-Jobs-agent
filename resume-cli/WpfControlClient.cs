using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using JobsManage.Control;

internal static class WpfControlClient
{
    public static async Task<(string Json, int ExitCode)> SendAsync(string requestJson, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeProtocol.GetCurrentUserPipeName(), PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(2000, cancellationToken);
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(requestJson.AsMemory(), cancellationToken);
            var response = await reader.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(response))
                return (Failure("EMPTY_RESPONSE", "WPF 控制服务没有返回响应。"), 1);
            return (response, GetExitCode(response));
        }
        catch (TimeoutException)
        {
            return (Failure("APP_NOT_RUNNING", "未连接到 WPF。请先启动 AI Jobs Agent。"), 1);
        }
        catch (OperationCanceledException)
        {
            return (Failure("CANCELLED", "等待 WPF 控制服务响应已取消。"), 1);
        }
        catch (IOException)
        {
            return (Failure("APP_NOT_RUNNING", "未连接到 WPF。请先启动 AI Jobs Agent。"), 1);
        }
        catch (Exception)
        {
            return (Failure("CONTROL_CHANNEL_FAILED", "无法访问 WPF 本地控制通道。"), 1);
        }
    }

    private static int GetExitCode(string response)
    {
        try
        {
            using var document = JsonDocument.Parse(response);
            return document.RootElement.TryGetProperty("status", out var status) && status.GetString() is "SUCCESS" or "RUNNING" or "WAITING_CONFIRM"
                ? 0
                : document.RootElement.TryGetProperty("status", out status) && status.GetString() == "NEEDS_HUMAN" ? 2 : 1;
        }
        catch { return 1; }
    }

    private static string Failure(string code, string message) => JsonSerializer.Serialize(new
    {
        schemaVersion = PipeProtocol.SchemaVersion,
        requestId = (string?)null,
        operationId = (string?)null,
        status = "FAILED",
        data = (object?)null,
        error = new { code, message, retryable = true, recoveryActions = new[] { "app.status" } },
        allowedActions = Array.Empty<string>(),
        timestamp = DateTimeOffset.Now
    });
}
