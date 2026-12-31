# 手动 csc 构建（绕过本沙箱不可用的 Roslyn 编译服务器命名管道；不依赖 MSBuild）。
# 正常环境直接 `dotnet build ZupuEditor\ZupuEditor.csproj -c Release` 即可；两者产物一致。
# 本脚本只编译 ZupuEditor/ 自己的源码（Data/ 与 Pdf/）；PDFsharp 从 NuGet 缓存引用并复制到输出目录。
param(
    [string]$Configuration = 'Release'
)
$cfg = $Configuration
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$sdk = 'C:\Program Files\dotnet\sdk\11.0.101'
if (-not (Test-Path (Join-Path $sdk 'Roslyn\bincore\csc.dll'))) {
    $sdk = (Get-ChildItem 'C:\Program Files\dotnet\sdk' -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
}
$csc = Join-Path $sdk 'Roslyn\bincore\csc.dll'
$refRoot = 'C:\Program Files\dotnet\packs'
$coreRef = (Get-ChildItem (Join-Path $refRoot 'Microsoft.NETCore.App.Ref') -Directory | Where-Object { $_.Name -like '11.*' } | Sort-Object Name -Descending | Select-Object -First 1).FullName + '\ref\net11.0'
$desktopRef = (Get-ChildItem (Join-Path $refRoot 'Microsoft.WindowsDesktop.App.Ref') -Directory | Where-Object { $_.Name -like '11.*' } | Sort-Object Name -Descending | Select-Object -First 1).FullName + '\ref\net11.0'
if (-not (Test-Path $coreRef)) { throw "Missing .NET 11 ref pack: $coreRef" }
if (-not (Test-Path $desktopRef)) { throw "Missing WindowsDesktop 11 ref pack: $desktopRef" }

$outDir = Join-Path $root "bin\$cfg\net11.0-windows"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# 只取本软件源码：排除 bin/obj。
$sources = Get-ChildItem $root -Recurse -Filter *.cs -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
    ForEach-Object { $_.FullName }
$rsp = Join-Path $root 'obj\build.rsp'
New-Item -ItemType Directory -Force -Path (Split-Path $rsp) | Out-Null
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('-nologo')
$lines.Add('-target:winexe')
$lines.Add('-platform:x86')
$lines.Add('-langversion:latest')
$lines.Add('-nullable:disable')
$lines.Add('-optimize+')
$lines.Add('-deterministic')
$lines.Add('-checked-')
$lines.Add('-warn:4')
$lines.Add('-nowarn:CS1591')
$lines.Add('-out:"' + (Join-Path $outDir 'ZupuEditor.dll') + '"')
$lines.Add('-win32icon:"' + (Join-Path $root 'assets\zupu.ico') + '"')
$lines.Add('-resource:"' + (Join-Path $root 'assets\zupu.ico') + '",ZupuEditor.assets.zupu.ico')
# 内置 PDF 字体子集：手动 csc 不读 csproj，需逐个 -resource 指定逻辑名。
foreach ($fontName in 'simsun-used.ttf','simkai-used.ttf','simsun-gb.ttf','simkai-gb.ttf','simsunb.ttf.gz') {
    $lines.Add('-resource:"' + (Join-Path $root ('Pdf\fonts\' + $fontName)) + '",ZupuEditor.Pdf.fonts.' + $fontName)
}
# AppSettings 用 System.Text.Json 源生成；csc 直接编译时要显式带生成器。
$jsonGen = Join-Path (Split-Path (Split-Path $coreRef -Parent) -Parent) 'analyzers\dotnet\cs\System.Text.Json.SourceGeneration.dll'
if (Test-Path $jsonGen) { $lines.Add('-analyzer:"' + $jsonGen + '"') }
foreach ($r in (Get-ChildItem $coreRef -Filter *.dll)) { $lines.Add('-r:"' + $r.FullName + '"') }
foreach ($r in (Get-ChildItem $desktopRef -Filter *.dll)) { $lines.Add('-r:"' + $r.FullName + '"') }

# PDFsharp（纯托管 PDF 生成）：从 NuGet 包缓存引用并复制到输出目录；未还原时先尝试 restore。
$pdfDir = Join-Path $env:USERPROFILE '.nuget\packages\pdfsharp\6.2.4\lib\net10.0'
$pkcsDir = Join-Path $env:USERPROFILE '.nuget\packages\system.security.cryptography.pkcs\8.0.1\lib\net8.0'
if (-not (Test-Path $pdfDir)) {
    & dotnet restore (Join-Path $root 'ZupuEditor.csproj') | Out-Null
}
if (-not (Test-Path $pdfDir)) {
    throw "Missing PDFsharp 6.2.4 package (restore ZupuEditor.csproj first): $pdfDir"
}
$runtimeDeps = New-Object System.Collections.Generic.List[string]
foreach ($d in (Get-ChildItem $pdfDir -Filter 'PdfSharp*.dll')) {
    $lines.Add('-r:"' + $d.FullName + '"')
    $runtimeDeps.Add($d.FullName)
}
$pkcs = Join-Path $pkcsDir 'System.Security.Cryptography.Pkcs.dll'
if (Test-Path $pkcs) {
    $lines.Add('-r:"' + $pkcs + '"')
    $runtimeDeps.Add($pkcs)
}
foreach ($s in $sources) { $lines.Add('"' + $s + '"') }
Set-Content -Path $rsp -Value $lines -Encoding UTF8

& dotnet exec $csc "@$rsp"
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

# 复制 PDFsharp 等纯托管依赖到输出目录（运行时由 ZupuEditor.dll 加载）
foreach ($d in $runtimeDeps) { Copy-Item -LiteralPath $d -Destination $outDir -Force }

# runtimeconfig（与 dotnet build 生成的一致；运行需要 32 位 .NET 11 桌面运行时）
$runtimeConfig = @'
{
  "runtimeOptions": {
    "tfm": "net11.0",
    "frameworks": [
      { "name": "Microsoft.NETCore.App", "version": "11.0.0" },
      { "name": "Microsoft.WindowsDesktop.App", "version": "11.0.0" }
    ],
    "configProperties": {
      "System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization": false,
      "System.Drawing.Design.UseModernColorDialog": false
    }
  }
}
'@
Set-Content -Path (Join-Path $outDir 'ZupuEditor.runtimeconfig.json') -Value $runtimeConfig -Encoding UTF8

# 生成 ZupuEditor.exe（apphost）：手动 csc 构建本身只输出 DLL，这里从 .NET SDK 的
# x86 apphost 模板复制并填入 "ZupuEditor.dll" 与 GUI 子系统标记；找不到模板时仅输出 DLL。
$exePath = Join-Path $outDir 'ZupuEditor.exe'
$exeBuilt = $false
try {
    $hostRoot = Join-Path $refRoot 'Microsoft.NETCore.App.Host.win-x86'
    $apphostPack = $null
    if (Test-Path $hostRoot) {
        $packs = Get-ChildItem $hostRoot -Directory |
            Where-Object { Test-Path (Join-Path $_.FullName 'runtimes\win-x86\native\apphost.exe') }
        $apphostPack = $packs | Where-Object { $_.Name -like '11.*' } |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if ($apphostPack -eq $null) {
            $apphostPack = $packs | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        }
    }
    if ($apphostPack -ne $null) {
        $template = Join-Path $apphostPack.FullName 'runtimes\win-x86\native\apphost.exe'
        $bytes = [System.IO.File]::ReadAllBytes($template)
        $placeholder = 'c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2'
        $at = [System.Text.Encoding]::ASCII.GetString($bytes).IndexOf($placeholder)
        if ($at -ge 0) {
            $dllName = [System.Text.Encoding]::ASCII.GetBytes('ZupuEditor.dll')
            for ($i = 0; $i -lt 64; $i++) {
                if ($i -lt $dllName.Length) { $bytes[$at + $i] = $dllName[$i] } else { $bytes[$at + $i] = 0 }
            }
            # PE 可选头 Subsystem：3=控制台，2=图形界面（WinForms 不显示控制台窗口）
            $pe = [System.BitConverter]::ToInt32($bytes, 0x3C)
            $subsystem = $pe + 24 + 68
            $bytes[$subsystem] = 2
            $bytes[$subsystem + 1] = 0
            [System.IO.File]::WriteAllBytes($exePath, $bytes)
            $exeBuilt = $true
        }
    }
} catch { $exeBuilt = $false }

Write-Host "Built: $(Join-Path $outDir 'ZupuEditor.dll')"
if ($exeBuilt) {
    Write-Host "       $(Join-Path $outDir 'ZupuEditor.exe')  (GUI; 需要 32 位 .NET 11 桌面运行时)"
} else {
    Write-Host "提示：未找到 x86 apphost 模板，未生成 ZupuEditor.exe；请用 run.cmd 或 32 位 dotnet 运行 DLL。"
}
Write-Host "Run: `"$(Join-Path $outDir 'ZupuEditor.exe')`" 或 run.cmd"
