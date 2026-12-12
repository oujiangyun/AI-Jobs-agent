param(
    [Parameter(Mandatory)][string]$CliPath,
    [Parameter(Mandatory)][string]$Operation,
    [hashtable]$Arguments = @{},
    [string]$SessionId
)

$ErrorActionPreference = 'Stop'
$cli = (Resolve-Path -LiteralPath $CliPath).ProviderPath
$request = @{
    schemaVersion = '1.0'
    requestId = [guid]::NewGuid().ToString('N')
    operation = $Operation
    arguments = $Arguments
}
if ($SessionId) { $request.sessionId = $SessionId }

# 显式使用 UTF-8 无 BOM，避免 Windows 标准输入编码损坏中文筛选条件。
$requestPath = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($requestPath, ($request | ConvertTo-Json -Depth 12 -Compress), [Text.UTF8Encoding]::new($false))
    $output = & $cli execute --input-file $requestPath
    $reply = ($output | Out-String) | ConvertFrom-Json -ErrorAction Stop
    if (-not $reply.status) { throw 'CLI did not return a protocol status.' }
    $reply | ConvertTo-Json -Depth 30 -Compress
}
finally {
    Remove-Item -LiteralPath $requestPath -ErrorAction SilentlyContinue
}
