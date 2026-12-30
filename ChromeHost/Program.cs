using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using JobsManage.Control;

// Chrome 使用长度前缀，WPF 使用逐行 JSON。标准输出只写协议帧。
using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
var stage = "连接 WPF";
var logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIJobsAgent");
void Log(string status)
{
    try
    {
        Directory.CreateDirectory(logDirectory);
        File.AppendAllText(Path.Combine(logDirectory, "chrome-host.log"),
            $"{DateTimeOffset.Now:O} {stage} {status}{Environment.NewLine}");
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
}

async Task SendAsync(byte[] bytes)
{
    await output.WriteAsync(BitConverter.GetBytes(bytes.Length));
    await output.WriteAsync(bytes);
    await output.FlushAsync();
}

try
{
    Log("启动");
    using var pipe = new NamedPipeClientStream(".", PipeProtocol.GetCurrentUserPipeName() + "-chrome",
        PipeDirection.InOut, PipeOptions.Asynchronous);
    await pipe.ConnectAsync(3000);
    Log("成功");
    using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
    using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
    while (true)
    {
        stage = "等待 WPF 指令";
        var request = await reader.ReadLineAsync() ?? throw new EndOfStreamException();
        stage = "发送 Chrome 指令";
        await SendAsync(Encoding.UTF8.GetBytes(request));
        stage = "读取 Chrome 响应";
        var length = new byte[4];
        await input.ReadExactlyAsync(length);
        var size = BitConverter.ToInt32(length);
        if (size is <= 0 or > 1048576) throw new InvalidDataException();
        var response = new byte[size];
        await input.ReadExactlyAsync(response);
        stage = "转发响应到 WPF";
        await writer.WriteLineAsync(Encoding.UTF8.GetString(response));
    }
}
catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidDataException)
{
    Log(ex.GetType().Name);
    try
    {
        await SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { operation = "hostError", stage, code = ex.GetType().Name }));
    }
    catch (IOException) { }
    Environment.ExitCode = 1;
}
