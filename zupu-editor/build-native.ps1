# 生成 Native AOT 原生 exe（不需要安装 .NET 运行时，单个 exe 即可运行）。
# 用法（在 software\ZupuEditor 或任意目录）：
#   powershell -NoProfile -ExecutionPolicy Bypass -File ZupuEditor\build-native.ps1
#   powershell ... -File ZupuEditor\build-native.ps1 -Architecture x64
# 产物：dist-native\win-x86\ZupuEditor.exe（默认 x86，与现有工程一致）；x64 为 win-x64。
# 前提：.NET 11 SDK + MSVC 链接器（Visual Studio 的「使用 C++ 的桌面开发」或 Build Tools）。
param(
    [ValidateSet('x86', 'x64')]
    [string]$Architecture = 'x86',
    [string]$Configuration = 'Release',
    [string]$OutDir = '',
    [string]$Source = 'https://api.nuget.org/v3/index.json',
    [switch]$KeepDebugSymbols
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$rid = "win-$Architecture"
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root "dist-native\$rid" }
$proj = Join-Path $root 'ZupuEditor.csproj'

$dotnet = 'dotnet'
$cmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($cmd) { $dotnet = $cmd.Source }

Write-Host "Native AOT publish ($rid, $Configuration) ..."
if (Test-Path $OutDir) { Remove-Item -LiteralPath $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$argsList = @(
    'publish', $proj,
    '-c', $Configuration,
    '-r', $rid,
    '-p:PublishAot=true',
    '-p:SelfContained=true',
    ('-p:PlatformTarget=' + $Architecture),
    ('-p:Platforms=' + $Architecture),
    '-p:_SuppressWinFormsTrimError=true',
    '-o', $OutDir
)
if (-not [string]::IsNullOrWhiteSpace($Source)) { $argsList += @('--source', $Source) }

& $dotnet @argsList
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$exe = Join-Path $OutDir 'ZupuEditor.exe'
if (-not (Test-Path $exe)) { throw "Native exe not found: $exe" }
if (-not $KeepDebugSymbols) {
    Get-ChildItem -LiteralPath $OutDir -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force
}
$sizeMb = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host ''
Write-Host "Native exe: $exe ($sizeMb MB, $rid; 无需 .NET 运行时)"
