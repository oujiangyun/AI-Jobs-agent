using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;

namespace MonkeyJob.Control;

internal sealed class ChromeBridge : IDisposable
{
    private const string Origin = "chrome-extension://gomcjfelgfhpemamgigagkelleieagod";
    // 同一个扩展为每个招聘站点各开一条通道；请求和响应只在对应通道内串行。
    private static readonly string[] Channels = ["yupao", "boss"];
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, Channel> _live = new(StringComparer.Ordinal);
    private readonly WebApplication _server;

    private sealed class Channel(WebSocket socket)
    {
        public WebSocket Socket { get; } = socket;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public volatile bool Ready;
    }

    public ChromeBridge()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 39751));
        _server = builder.Build();
        _server.UseWebSockets();
        _server.Run(ConnectAsync);
        _ = StartAsync();
    }

    public bool IsConnected(string channel) => _live.TryGetValue(channel, out var live) && live.Ready;

    private async Task StartAsync()
    {
        try { await _server.StartAsync(_stop.Token); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Chrome bridge: {ex.Message}"); }
    }

    private async Task ConnectAsync(HttpContext context)
    {
        var name = context.Request.Path.Value?.Trim('/');
        if (name == null || !Channels.Contains(name) || !context.WebSockets.IsWebSocketRequest ||
            context.Request.Headers.Origin.ToString() != Origin)
        {
            context.Response.StatusCode = 403;
            return;
        }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var channel = new Channel(socket);
        if (_live.TryRemove(name, out var previous)) previous.Socket.Abort();
        _live[name] = channel;
        try
        {
            while (socket.State == WebSocketState.Open && !_stop.IsCancellationRequested)
            {
                var response = await ExchangeAsync(name, new { operation = "ping" }, _stop.Token, socket);
                if (!response.GetProperty("ok").GetBoolean()) break;
                channel.Ready = true;
                await Task.Delay(3000, _stop.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException or JsonException or ObjectDisposedException) { }
        finally
        {
            channel.Ready = false;
            if (_live.TryGetValue(name, out var current) && current == channel) _live.TryRemove(name, out _);
        }
    }

    public async Task<JsonElement> ExchangeAsync(string channel, object command, CancellationToken token, WebSocket? expected = null)
    {
        if (!_live.TryGetValue(channel, out var live)) throw new IOException("Chrome disconnected");
        await live.Gate.WaitAsync(token);
        var socket = live.Socket;
        try
        {
            if (socket.State != WebSocketState.Open || (expected != null && expected != socket))
                throw new IOException("Chrome disconnected");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, _stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(command), WebSocketMessageType.Text, true, timeout.Token);
            using var data = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var part = await socket.ReceiveAsync(buffer, timeout.Token);
                if (part.MessageType != WebSocketMessageType.Text || data.Length + part.Count > 1048576)
                    throw new IOException("Invalid Chrome response");
                data.Write(buffer, 0, part.Count);
                if (part.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(data.ToArray());
            }
        }
        catch (WebSocketException ex)
        {
            socket.Abort();
            throw new IOException("Chrome disconnected", ex);
        }
        catch
        {
            if (expected == null || socket == expected) socket.Abort();
            throw;
        }
        finally { live.Gate.Release(); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var live in _live.Values) live.Socket.Abort();
        _ = _server.DisposeAsync();
    }
}
