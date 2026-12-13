using System.IO.Pipes;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using JobsManage.Control;

namespace MonkeyJob.Control;

internal sealed class LocalControlServer : IAsyncDisposable
{
    private const int MaxRequestChars = 1024 * 1024;
    private readonly Func<JsonElement, CancellationToken, Task<object>> _handler;
    private readonly Action<string>? _log;
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _listenTask;

    public LocalControlServer(Func<JsonElement, CancellationToken, Task<object>> handler, Action<string>? log = null)
    {
        _handler = handler;
        _log = log;
    }

    public string PipeName => PipeProtocol.GetCurrentUserPipeName();

    public void Start()
    {
        _listenTask ??= ListenAsync(_shutdown.Token);
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                object response;
                if (string.IsNullOrWhiteSpace(line) || line.Length > MaxRequestChars)
                {
                    response = Error("INVALID_REQUEST", "请求为空或超过 1 MiB。", false);
                }
                else
                {
                    try
                    {
                        using var document = JsonDocument.Parse(line);
                        // 仅在诊断请求中记录 WPF 处理耗时，包含浏览器操作及结果解析。
                        var start = Stopwatch.GetTimestamp();
                        response = await _handler(document.RootElement, cancellationToken).ConfigureAwait(false);
                        if (document.RootElement.ValueKind == JsonValueKind.Object &&
                            document.RootElement.TryGetProperty("measureTiming", out var enabled) &&
                            enabled.ValueKind == JsonValueKind.True)
                        {
                            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            var measuredResponse = JsonSerializer.SerializeToNode(response)!.AsObject();
                            measuredResponse["wpfOperationMs"] = elapsedMs;
                            response = measuredResponse;
                        }
                    }
                    catch (JsonException)
                    {
                        response = Error("INVALID_JSON", "请求不是有效的 JSON 对象。", false);
                    }
                    catch (Exception)
                    {
                        response = Error("OPERATION_FAILED", "控制操作失败，请读取应用日志并重试。", true);
                    }
                }
                await writer.WriteLineAsync(JsonSerializer.Serialize(response)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                // Client disconnected; accept the next request.
            }
            catch (Exception)
            {
                _log?.Invoke("本地控制通道发生错误；详细异常未写入控制响应。");
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static object Error(string code, string message, bool retryable) => new
    {
        schemaVersion = PipeProtocol.SchemaVersion,
        requestId = (string?)null,
        operationId = (string?)null,
        status = "FAILED",
        data = (object?)null,
        error = new { code, message, retryable, recoveryActions = Array.Empty<string>() },
        allowedActions = Array.Empty<string>(),
        timestamp = DateTimeOffset.Now
    };

    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_listenTask != null)
        {
            try { await _listenTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _shutdown.Dispose();
    }
}
