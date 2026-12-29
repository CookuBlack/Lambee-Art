#Requires -Version 7.0
# ============================================================================
#  Lambee Art · 羊仔本地 AI 创作台
#  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
#  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
#  Author fingerprint: LA-F9B1-A74B-ADD8  ·  CookuBlack  ·  Lambee Art
# ============================================================================
<#
.SYNOPSIS
    构建 Lambee Art（羊仔本地 AI 创作台）Windows 离线安装包。

.DESCRIPTION
    流程：
      1. 构建 Release 解决方案（主程序 + 8 个插件）
      2. 发布 win-x64 自包含（self-contained、ReadyToRun）的主程序
      3. 合入插件目录与卸载程序 uninstall.exe
      4. 压缩为 payload.zip 并嵌入 WPF 安装器（net48，无需额外运行时）
      5. 输出 dist\LambeeArt-Setup-<Version>.exe

.PARAMETER SkipAppBuild
    跳过第 1~2 步，直接复用上次暂存的应用目录（调试安装器 UI 时使用）。

.PARAMETER SkipInstallerTests
    跳过对安装器内置校验的快速自检（当前仅保留参数，便于扩展）。

.EXAMPLE
    pwsh -File installer\build-installer.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Version = '1.0.0',
    [switch]$SkipAppBuild
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$scriptDir   = $PSScriptRoot
$repoRoot    = Split-Path -Parent $scriptDir
$dotnet      = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }

$appProj        = Join-Path $repoRoot 'src\SheepComfy.App\SheepComfy.App.csproj'
$solution       = Join-Path $repoRoot 'LambeeArt.sln'
$setupProj      = Join-Path $scriptDir 'LambeeArt.Setup\LambeeArt.Setup.csproj'
$uninstallerProj = Join-Path $scriptDir 'LambeeArt.Uninstaller\LambeeArt.Uninstaller.csproj'

$stageRoot      = Join-Path $scriptDir '.stage'
$stageApp       = Join-Path $stageRoot 'app'
$payloadZip     = Join-Path $stageRoot 'payload.zip'
$setupResources = Join-Path $scriptDir 'LambeeArt.Setup\Resources'
$setupEmbedded  = Join-Path $setupResources 'payload.zip'
$distDir        = Join-Path $repoRoot 'dist'
$setupOut       = Join-Path $distDir "LambeeArt-Setup-$Version.exe"

function Write-Step([string]$Message) {
    Write-Host ''
    Write-Host "==> $Message" -ForegroundColor Red
}

function Invoke-DotNet([string[]]$Arguments, [string]$Title) {
    & $dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Title 失败（退出码 $LASTEXITCODE）" }
}

if (-not (Test-Path -LiteralPath $repoRoot)) { throw '找不到仓库根目录。' }

if (-not $SkipAppBuild) {
    Write-Step "构建 Release 解决方案"
    Invoke-DotNet @('build', $solution, '-c', $Configuration, '-v', 'q', '--nologo') '解决方案构建'

    Write-Step "发布主程序（$Runtime 自包含）"
    if (Test-Path -LiteralPath $stageApp) { Remove-Item -LiteralPath $stageApp -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stageApp | Out-Null
    Invoke-DotNet @(
        'publish', $appProj,
        '-c', $Configuration,
        '-r', $Runtime,
        '--self-contained', 'true',
        '-p:PublishReadyToRun=true',
        '-p:DebugType=none',
        '-p:DebugSymbols=false',
        '-o', $stageApp,
        '-v', 'q', '--nologo'
    ) '主程序发布'
}

if (-not (Test-Path -LiteralPath (Join-Path $stageApp 'LambeeArt.exe'))) {
    throw '暂存目录缺少 LambeeArt.exe，请先完整执行一次构建（不要加 -SkipAppBuild）。'
}

Write-Step '构建卸载程序（net48）'
Invoke-DotNet @('build', $uninstallerProj, '-c', $Configuration, '-v', 'q', '--nologo') '卸载程序构建'
$uninstallerExe = Join-Path $scriptDir "LambeeArt.Uninstaller\bin\$Configuration\net48\LambeeArt.Uninstaller.exe"
if (-not (Test-Path -LiteralPath $uninstallerExe)) { throw "未找到卸载程序：$uninstallerExe" }
Copy-Item -LiteralPath $uninstallerExe -Destination (Join-Path $stageApp 'uninstall.exe') -Force

Write-Step '合入插件目录'
$pluginsSource = Join-Path $repoRoot "src\SheepComfy.App\bin\$Configuration\net8.0-windows\plugins"
if (-not (Test-Path -LiteralPath $pluginsSource)) { throw "未找到插件输出目录：$pluginsSource" }
$pluginsTarget = Join-Path $stageApp 'plugins'
if (Test-Path -LiteralPath $pluginsTarget) { Remove-Item -LiteralPath $pluginsTarget -Recurse -Force }
Copy-Item -LiteralPath $pluginsSource -Destination $pluginsTarget -Recurse -Force

Write-Step '清理调试文件与无关内容'
Get-ChildItem -LiteralPath $stageApp -Recurse -File -Include '*.pdb', '*.xml' |
    Where-Object { $_.Name -ne 'LambeeArt.RuntimeConfig.json' } |
    Remove-Item -Force -ErrorAction SilentlyContinue
$workData = Join-Path $stageApp 'WorkData'
if (Test-Path -LiteralPath $workData) { Remove-Item -LiteralPath $workData -Recurse -Force }
# 仅保留简体中文与英文的框架资源，减小体积
$satelliteDirs = @('cs', 'de', 'es', 'fr', 'it', 'ja', 'ko', 'pl', 'pt-BR', 'ru', 'tr', 'zh-Hant')
foreach ($sat in $satelliteDirs) {
    $dir = Join-Path $stageApp $sat
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
}
# 移除不可达的调试辅助工具（保留运行时必需文件）
foreach ($extra in @('createdump.exe', 'mscordaccore.dll', 'mscordaccore.dbi.dll', 'mscordbi.dll', 'mscordbi.dbi.dll')) {
    $file = Join-Path $stageApp $extra
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
}

Write-Step '生成 payload.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path -LiteralPath $payloadZip) { Remove-Item -LiteralPath $payloadZip -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stageApp,
    $payloadZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)
$zipInfo = Get-Item -LiteralPath $payloadZip
Write-Host ("payload.zip：{0:N1} MB" -f ($zipInfo.Length / 1MB))

$payloadMb = [math]::Round($zipInfo.Length / 1MB, 2)

New-Item -ItemType Directory -Force -Path $setupResources | Out-Null
Copy-Item -LiteralPath $payloadZip -Destination $setupEmbedded -Force
if (-not (Test-Path -LiteralPath $setupEmbedded)) { throw '复制 payload.zip 失败。' }

Write-Step '构建安装包（net48 WPF）'
Invoke-DotNet @(
    'build', $setupProj,
    '-c', $Configuration,
    '-v', 'q', '--nologo',
    "-p:Version=$Version",
    "-p:AssemblyVersion=$Version.0",
    "-p:FileVersion=$Version.0",
    "-p:PayloadSizeMb=$payloadMb"
) '安装包构建'

$setupBuilt = Join-Path $scriptDir "LambeeArt.Setup\bin\$Configuration\net48\LambeeArt-Setup.exe"
if (-not (Test-Path -LiteralPath $setupBuilt)) { throw "未找到安装包输出：$setupBuilt" }

New-Item -ItemType Directory -Force -Path $distDir | Out-Null
Copy-Item -LiteralPath $setupBuilt -Destination $setupOut -Force

$outInfo = Get-Item -LiteralPath $setupOut
$hash = (Get-FileHash -LiteralPath $setupOut -Algorithm SHA256).Hash
Write-Step '构建完成'
Write-Host ("安装包：{0}" -f $setupOut)
Write-Host ("大小：{0:N1} MB" -f ($outInfo.Length / 1MB))
Write-Host ("SHA256：{0}" -f $hash)