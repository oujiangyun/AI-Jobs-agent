param(
    [string]$CliPath,
    [Parameter(Mandatory)][string]$Operation,
    [hashtable]$Arguments = @{},
    [string]$SessionId
)

$ErrorActionPreference = 'Stop'
$cli = & (Join-Path $PSScriptRoot 'find-jobs-cli.ps1') -CliPath $CliPath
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
    $jsonOptions = @{ ErrorAction = 'Stop' }
    if ((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')) { $jsonOptions.DateKind = 'String' }
    $reply = ($output | Out-String) | ConvertFrom-Json @jsonOptions
    if (-not $reply.status) { throw 'CLI did not return a protocol status.' }
    # 保留原始带时区字段，为 Skill 补充本机可读的到期时间。
    foreach ($item in @($reply.data, $reply.data.autonomousApply)) {
        if ($item -and $item.expiresAt) {
            $expiry = if ($item.expiresAt -is [datetime] -or $item.expiresAt -is [DateTimeOffset]) {
                [DateTimeOffset]$item.expiresAt
            } else {
                [DateTimeOffset]::Parse([string]$item.expiresAt, [Globalization.CultureInfo]::InvariantCulture)
            }
            $item | Add-Member -NotePropertyName expiresAtLocal -NotePropertyValue $expiry.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss zzz') -Force
        }
    }
    # 只有端到端确认 CLI 能连上 WPF 才更新登记，不修改系统环境变量。
    if ($Operation -eq 'app.status' -and $reply.status -eq 'SUCCESS' -and $reply.data.sessionId -and $env:LOCALAPPDATA) {
        try {
            $registrationFolder = Join-Path $env:LOCALAPPDATA 'AIJobsAgent'
            [IO.Directory]::CreateDirectory($registrationFolder) | Out-Null
            [IO.File]::WriteAllText((Join-Path $registrationFolder 'cli.path'), $cli, [Text.UTF8Encoding]::new($false))
        }
        catch { Write-Verbose 'CLI 路径登记写入失败，当前调用结果仍可使用。' }
    }
    $reply | ConvertTo-Json -Depth 30 -Compress
}
finally {
    Remove-Item -LiteralPath $requestPath -ErrorAction SilentlyContinue
}
