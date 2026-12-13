[CmdletBinding()]
param([string]$CliPath, [switch]$Register)

$ErrorActionPreference = 'Stop'
$cache = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'AIJobsAgent\cli.path' }

# 首次安装可以在 WPF 启动前登记路径。
if ($Register) {
    if (!$CliPath -or !$cache -or !(Test-Path -LiteralPath $CliPath -PathType Leaf)) {
        throw 'CLI_PATH_INVALID：请使用 -Register -CliPath 指定有效的 resume-cli.cmd。'
    }
    $registered = (Resolve-Path -LiteralPath $CliPath).ProviderPath
    if ([IO.Path]::GetFileName($registered) -ne 'resume-cli.cmd') { throw 'CLI_PATH_INVALID：请选择 resume-cli.cmd。' }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($cache)) | Out-Null
    [IO.File]::WriteAllText($cache, $registered, [Text.UTF8Encoding]::new($false))
    return $registered
}

# 显式路径优先。路径不正确时直接反馈，避免悄悄连到另一个副本。
$hint = if ($CliPath) { $CliPath } else { $env:AI_JOBS_AGENT_CLI }
if ($hint) {
    if (-not (Test-Path -LiteralPath $hint -PathType Leaf)) {
        throw 'CLI_PATH_INVALID：请提供有效的 resume-cli.cmd 路径。'
    }
    return (Resolve-Path -LiteralPath $hint).ProviderPath
}

# 优先读取上次连通 WPF 的路径。移动项目后，旧路径失效会继续定向查找。
if ($cache -and (Test-Path -LiteralPath $cache -PathType Leaf)) {
    try {
        $registered = ([IO.File]::ReadAllText($cache)).Trim()
        if ($registered -and [IO.Path]::IsPathRooted($registered) -and
            (Test-Path -LiteralPath $registered -PathType Leaf)) {
            return (Resolve-Path -LiteralPath $registered).ProviderPath
        }
    }
    catch { Write-Verbose 'CLI 路径登记不可读，继续定向查找。' }
}

# 正在运行的 WPF 可以提供安装目录；只向上检查有限层级的固定文件名。
$startFolders = @(
    Get-Process -Name MonkeyJob -ErrorAction SilentlyContinue | ForEach-Object {
        if ($_.Path) { Split-Path -Parent $_.Path }
    }
)
# 支持从项目目录或随源码分发的 Skill 启动。
$startFolders += @((Get-Location).ProviderPath, $PSScriptRoot)
foreach ($installRoot in @($env:LOCALAPPDATA, $env:ProgramFiles, ${env:ProgramFiles(x86)})) {
    if ($installRoot) { $startFolders += (Join-Path $installRoot 'AIJobsAgent') }
}
$visited = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

foreach ($folder in $startFolders) {
    if (-not $folder) { continue }
    $directory = [IO.DirectoryInfo]::new($folder)
    for ($depth = 0; $directory -and $depth -lt 7; $depth++) {
        if ($visited.Add($directory.FullName)) {
            foreach ($relativePath in @('resume-cli\resume-cli.cmd', 'resume-cli.cmd')) {
                $candidate = Join-Path $directory.FullName $relativePath
                if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                    return (Resolve-Path -LiteralPath $candidate).ProviderPath
                }
            }
        }
        $directory = $directory.Parent
    }
}

throw 'CLI_NOT_FOUND：请启动 AI Jobs Agent 的 WPF 软件，或提供 resume-cli.cmd 所在路径。未执行全盘搜索。'
