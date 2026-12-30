$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'bin\Release\net11.0-windows\ChromeHost.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Build ChromeHost in Release first.' }
$name = 'com.aijobs.yupao'
$manifest = Join-Path (Split-Path $exe) 'native-host.json'
$settings = @{
    name = $name
    description = 'AI Jobs Agent Yupao bridge'
    path = $exe
    type = 'stdio'
    allowed_origins = @('chrome-extension://gomcjfelgfhpemamgigagkelleieagod/')
}
[IO.File]::WriteAllText($manifest, ($settings | ConvertTo-Json))
$registry = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Google\Chrome\NativeMessagingHosts\$name")
try { $registry.SetValue('', $manifest) } finally { $registry.Dispose() }
