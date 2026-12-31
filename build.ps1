<#
.SYNOPSIS
    一键构建并打包 ZupuEditor（族谱简易编辑器）。
.DESCRIPTION
    默认执行托管 Release|x86 构建并打包为 dist\ZupuEditor-win-x86.zip；
    加 -NativeAot 时额外调用 zupu-editor\build-native.ps1 生成免运行时的单文件 exe 压缩包。
.EXAMPLE
    .\build.ps1
    .\build.ps1 -NativeAot
    .\build.ps1 -NativeAot -Architecture x64
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$NativeAot,
    [ValidateSet('x86', 'x64')]
    [string]$Architecture = 'x86',
    [switch]$SkipRestore
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = $PSScriptRoot
$proj = Join-Path $root 'zupu-editor\ZupuEditor.csproj'
$dist = Join-Path $root 'dist'
$managedOut = Join-Path $root ("zupu-editor\bin\$Configuration\net11.0-windows")
$managedPack = Join-Path $dist 'ZupuEditor-win-x86'

if (-not (Test-Path -LiteralPath $proj)) { throw "找不到工程文件：$proj" }
$dotnet = Get-Command dotnet -ErrorAction Stop
Write-Host "== ZupuEditor 自动构建 ($Configuration) ==" -ForegroundColor Cyan

# ---------- 1. 托管构建（x86，需 32 位 .NET 11 桌面运行时） ----------
if (-not $SkipRestore) {
    Write-Host "[1/3] 还原 NuGet 依赖 ..." -ForegroundColor Yellow
    & $dotnet.Source restore $proj
    if ($LASTEXITCODE -ne 0) {
        $cache = Join-Path $env:USERPROFILE '.nuget\packages'
        if (Test-Path -LiteralPath $cache) {
            Write-Warning "在线还原失败，尝试使用本机 NuGet 缓存离线还原：$cache"
            & $dotnet.Source restore $proj --source $cache
        }
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore 失败，退出码 $LASTEXITCODE" }
    }
}

Write-Host "[2/3] 构建托管版 (Release|x86) ..." -ForegroundColor Yellow
& $dotnet.Source build $proj -c $Configuration --no-restore
if ($LASTEXITCODE -ne 0) { throw "dotnet build 失败，退出码 $LASTEXITCODE" }
if (-not (Test-Path -LiteralPath (Join-Path $managedOut 'ZupuEditor.dll'))) {
    throw "未找到构建产物：$managedOut\ZupuEditor.dll"
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null
if (Test-Path -LiteralPath $managedPack) { Remove-Item -LiteralPath $managedPack -Recurse -Force }
New-Item -ItemType Directory -Force -Path $managedPack | Out-Null
Copy-Item -Path (Join-Path $managedOut '*') -Destination $managedPack -Recurse -Force

$managedZip = Join-Path $dist 'ZupuEditor-win-x86.zip'
if (Test-Path -LiteralPath $managedZip) { Remove-Item -LiteralPath $managedZip -Force }
Compress-Archive -Path (Join-Path $managedPack '*') -DestinationPath $managedZip -CompressionLevel Optimal
if (-not (Test-Path -LiteralPath $managedZip)) { throw "打包失败，未生成 $managedZip" }
Write-Host "  已生成：$managedZip" -ForegroundColor Green

# ---------- 2. 可选 Native AOT 单文件（免 .NET 运行时，需 MSVC） ----------
if ($NativeAot) {
    $rid = "win-$Architecture"
    Write-Host "[3/3] 构建 Native AOT 原生 exe ($rid，需 MSVC 链接器) ..." -ForegroundColor Yellow
    & (Join-Path $root 'zupu-editor\build-native.ps1') -Architecture $Architecture -Configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw "Native AOT 构建失败，退出码 $LASTEXITCODE" }

    $nativeExe = Join-Path $root ("zupu-editor\dist-native\$rid\ZupuEditor.exe")
    if (-not (Test-Path -LiteralPath $nativeExe)) { throw "未找到 Native AOT 产物：$nativeExe" }
    $nativeZip = Join-Path $dist "ZupuEditor-native-$rid.zip"
    if (Test-Path -LiteralPath $nativeZip) { Remove-Item -LiteralPath $nativeZip -Force }
    Compress-Archive -LiteralPath $nativeExe -DestinationPath $nativeZip -CompressionLevel Optimal
    Write-Host "  已生成：$nativeZip" -ForegroundColor Green
}

Write-Host ''
Write-Host '构建完成。产物目录：' $dist -ForegroundColor Cyan
Get-ChildItem -LiteralPath $dist -Filter '*.zip' | ForEach-Object {
    Write-Host ("  {0}  ({1:N1} MB)" -f $_.Name, ($_.Length / 1MB))
}
