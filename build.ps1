param(
    [switch]$Admin,
    [string]$OutputName = 'PulseMonitor',
    [string]$OutputDir = 'build'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw '找不到 .NET Framework C# 编译器 csc.exe' }

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$outDir = Join-Path $root $OutputDir
New-Item -ItemType Directory -Force $outDir | Out-Null

$manifest = if ($Admin) { 'app.admin.manifest' } else { 'app.asinvoker.manifest' }
$sources = Get-ChildItem (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }

$refs = @(
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'System.Management.dll'),
    (Join-Path $framework 'System.Core.dll'),
    (Join-Path $framework 'System.Xml.dll'),
    (Join-Path $root 'lib\Microsoft.Diagnostics.Tracing.TraceEvent.dll')
)
foreach ($r in $refs) { if (-not (Test-Path $r)) { throw "缺少引用: $r" } }

$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug-',
    ('/out:' + (Join-Path $outDir ($OutputName + '.exe'))),
    ('/win32icon:' + (Join-Path $root 'assets\pulse.ico')),
    ('/win32manifest:' + (Join-Path $root $manifest)),
    ('/resource:' + (Join-Path $root 'src\MainWindow.xaml') + ',PulseMonitor.MainWindow.xaml'),
    ('/resource:' + (Join-Path $root 'assets\pulse.ico') + ',PulseMonitor.pulse.ico'),
    ('/resource:' + (Join-Path $root 'lib\Microsoft.Diagnostics.Tracing.TraceEvent.dll') + ',PulseMonitor.TraceEvent.dll')
)
foreach ($r in $refs) { $cscArgs += ('/r:' + $r) }
$cscArgs += $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$exe = Join-Path $outDir ($OutputName + '.exe')
Write-Host ('编译成功: {0} ({1:N1} MB)' -f $exe, ((Get-Item $exe).Length / 1MB)) -ForegroundColor Green
