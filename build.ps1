#Requires -Version 7.0
# ============================================================================
#  Lambee Art · 羊仔本地 AI 创作台
#  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
#  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
#  Author fingerprint: LA-6A14-D09A-4F24  ·  CookuBlack  ·  Lambee Art
# ============================================================================
<#
.SYNOPSIS
    Lambee Art 一键构建脚本：编译应用 / 制作 Windows 离线安装包。

.DESCRIPTION
    在仓库根目录运行（任何当前目录均可），支持三种模式：
      All       （默认）Release 构建 + win-x64 自包含发布 + 制作安装包 dist\LambeeArt-Setup-<Version>.exe
      App       只做 Release 解决方案构建，用于快速验证代码能否通过编译
      Installer 复用上一次发布暂存目录，只重新生成 payload 与安装包

    具体打包流程由 installer\build-installer.ps1 完成，本脚本负责参数、环境检查、清理和结果汇总。

.PARAMETER Mode
    构建模式：All / App / Installer，默认 All。

.PARAMETER Version
    安装包版本号，默认自动读取 src\SheepComfy.App\SheepComfy.App.csproj 中的 <Version>。

.PARAMETER Clean
    构建前清理临时产物（installer\.stage、payload.zip、安装器 bin/obj）。
    不能与 -Mode Installer 同时使用。

.PARAMETER OpenDist
    构建完成后在资源管理器中选中生成的文件。

.EXAMPLE
    pwsh -File .\build.ps1
    完整构建并制作安装包。

.EXAMPLE
    pwsh -File .\build.ps1 -Mode App
    只编译 Release 解决方案，不打包。

.EXAMPLE
    pwsh -File .\build.ps1 -Mode Installer
    复用上次发布目录，只重新打包安装包。

.EXAMPLE
    pwsh -File .\build.ps1 -Clean -OpenDist
    清理后完整构建，并在资源管理器中选中安装包。

.EXAMPLE
    pwsh -File .\build.ps1 -Version 1.1.0
    以指定版本号完整构建安装包。
#>
[CmdletBinding()]
param(
    [ValidateSet('All', 'App', 'Installer')]
    [string]$Mode = 'All',

    [string]$Version,

    [switch]$Clean,

    [switch]$OpenDist
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$global:LASTEXITCODE = 0

$repoRoot        = $PSScriptRoot
$solution        = Join-Path $repoRoot 'LambeeArt.sln'
$appProj         = Join-Path $repoRoot 'src\SheepComfy.App\SheepComfy.App.csproj'
$appExe          = Join-Path $repoRoot 'src\SheepComfy.App\bin\Release\net8.0-windows\LambeeArt.exe'
$installerScript = Join-Path $repoRoot 'installer\build-installer.ps1'
$installerDir    = Join-Path $repoRoot 'installer'
$stageDir        = Join-Path $installerDir '.stage'
$distDir         = Join-Path $repoRoot 'dist'

function Write-Step([string]$Message) {
    Write-Host ''
    Write-Host "==> $Message" -ForegroundColor Red
}

function Write-Detail([string]$Message) {
    Write-Host "    $Message" -ForegroundColor DarkGray
}

function Get-DisplayPath([string]$Path) {
    if ($Path.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($repoRoot.Length).TrimStart('\', '/')
    }
    return $Path
}

function Resolve-AppVersion {
    if (-not [string]::IsNullOrWhiteSpace($Version)) { return $Version.Trim() }
    if (Test-Path -LiteralPath $appProj) {
        $text = Get-Content -LiteralPath $appProj -Raw -Encoding UTF8
        if ($text -match '<Version>\s*([^<\s]+)\s*</Version>') { return $Matches[1] }
    }
    return '1.0.0'
}

function Find-BlockingProcesses {
    $blockers = @()
    foreach ($name in @('LambeeArt', 'LambeeArt-Setup', 'LambeeArt.Uninstaller')) {
        foreach ($process in @(Get-Process -Name $name -ErrorAction SilentlyContinue)) {
            $path = $null
            try { $path = $process.Path } catch { $path = $null }
            if ([string]::IsNullOrEmpty($path)) { continue }
            if (-not $path.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) { continue }

            if ($name -eq 'LambeeArt') {
                # 只有 Release 输出目录或安装包暂存目录里的实例会占用构建产物；Debug 实例不受影响。
                if ($path -match '\\bin\\Release\\|\\installer\\\.stage\\') { $blockers += $process }
            }
            elseif ($Mode -ne 'App') {
                $blockers += $process
            }
        }
    }
    return @($blockers)
}

function Remove-BuildTarget([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        Remove-Item -LiteralPath $Path -Recurse -Force
        Write-Detail "已清理 $(Get-DisplayPath $Path)"
    }
}

# ---------------------------------------------------------------------------
# 参数与环境检查
# ---------------------------------------------------------------------------
$Version = Resolve-AppVersion
if ($Version -notmatch '^\d+(\.\d+){1,3}$') {
    Write-Host "版本号格式无效：$Version（示例：1.0.0）" -ForegroundColor Red
    exit 1
}
if ($Clean -and $Mode -eq 'Installer') {
    Write-Host '-Mode Installer 需要复用 installer\.stage\app，不能与 -Clean 同时使用；请改用 -Mode All 完整构建。' -ForegroundColor Red
    exit 1
}
if (-not (Test-Path -LiteralPath $solution)) {
    Write-Host "找不到解决方案：$solution" -ForegroundColor Red
    exit 1
}
if (-not (Test-Path -LiteralPath $installerScript)) {
    Write-Host "找不到安装包脚本：$installerScript" -ForegroundColor Red
    exit 1
}

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $dotnetCommand) {
        Write-Host '未找到 dotnet。请先安装 .NET 8 SDK：https://dotnet.microsoft.com/download/dotnet/8.0' -ForegroundColor Red
        exit 1
    }
    $dotnet = $dotnetCommand.Source
}
$sdkOutput = @(& $dotnet --version 2>&1)
$sdkExitCode = $LASTEXITCODE
$sdkVersion = ''
if ($sdkExitCode -eq 0 -and $sdkOutput.Count -gt 0) {
    $sdkVersion = ([string]($sdkOutput | Select-Object -First 1)).Trim()
}
if ($sdkExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($sdkVersion)) {
    Write-Host '无法执行 dotnet --version，请检查 .NET SDK 安装。' -ForegroundColor Red
    exit 1
}

$modeLabel = switch ($Mode) {
    'All'       { '完整构建（应用 + 安装包）' }
    'App'       { '仅编译 Release 解决方案' }
    'Installer' { '仅重新打包安装包（复用上次发布）' }
}

Write-Host ''
Write-Host '  Lambee Art · 一键构建' -ForegroundColor Red
Write-Host ("  模式：{0}" -f $modeLabel)
Write-Host ("  版本：{0}" -f $Version)
Write-Host ("  SDK ：dotnet {0}" -f $sdkVersion) -ForegroundColor DarkGray
Write-Host ("  仓库：{0}" -f $repoRoot) -ForegroundColor DarkGray

$blockers = @(Find-BlockingProcesses)
if ($blockers.Count -gt 0) {
    Write-Host ''
    Write-Host '检测到以下 Lambee Art 程序正在运行，会占用构建输出文件：' -ForegroundColor Yellow
    foreach ($process in $blockers) {
        Write-Host ("    PID {0,-6} {1}" -f $process.Id, $process.Path) -ForegroundColor Yellow
    }
    Write-Host '请先手动退出这些程序，然后重新运行构建脚本。' -ForegroundColor Yellow
    exit 1
}

# ---------------------------------------------------------------------------
# 可选清理
# ---------------------------------------------------------------------------
if ($Clean) {
    Write-Step '清理旧的构建产物'
    Remove-BuildTarget $stageDir
    Remove-BuildTarget (Join-Path $installerDir 'LambeeArt.Setup\Resources\payload.zip')
    Remove-BuildTarget (Join-Path $installerDir 'LambeeArt.Setup\bin')
    Remove-BuildTarget (Join-Path $installerDir 'LambeeArt.Setup\obj')
    Remove-BuildTarget (Join-Path $installerDir 'LambeeArt.Uninstaller\bin')
    Remove-BuildTarget (Join-Path $installerDir 'LambeeArt.Uninstaller\obj')
}

$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
try {
    if ($Mode -eq 'App') {
        Write-Step '构建 Release 解决方案'
        & $dotnet build $solution -c Release --nologo -v minimal
        if ($LASTEXITCODE -ne 0) { throw "解决方案构建失败（退出码 $LASTEXITCODE）" }
        if (-not (Test-Path -LiteralPath $appExe)) { throw "未找到构建输出：$appExe" }
        $target = $appExe
        $resultLabel = '应用'
    }
    else {
        if ($Mode -eq 'Installer' -and -not (Test-Path -LiteralPath (Join-Path $stageDir 'app\LambeeArt.exe'))) {
            throw '未找到 installer\.stage\app\LambeeArt.exe；请先执行一次完整构建：pwsh -File .\build.ps1'
        }

        $installerArgs = @{
            Configuration = 'Release'
            Runtime       = 'win-x64'
            Version       = $Version
        }
        if ($Mode -eq 'Installer') { $installerArgs['SkipAppBuild'] = $true }

        & $installerScript @installerArgs
        if ($LASTEXITCODE -ne 0) { throw "安装包构建失败（退出码 $LASTEXITCODE）" }

        $target = Join-Path $distDir "LambeeArt-Setup-$Version.exe"
        if (-not (Test-Path -LiteralPath $target)) { throw "未找到安装包输出：$target" }
        $resultLabel = '安装包'
    }

    $stopwatch.Stop()
    $info = Get-Item -LiteralPath $target
    $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
    $line = '-' * 68

    Write-Host ''
    Write-Host $line -ForegroundColor DarkGray
    Write-Host ("  构建完成 · {0} · 用时 {1}" -f $resultLabel, $stopwatch.Elapsed.ToString('mm\:ss')) -ForegroundColor Green
    Write-Host ("  文件：{0}" -f $info.FullName)
    Write-Host ("  大小：{0:N1} MB" -f ($info.Length / 1MB))
    Write-Host ("  SHA256：{0}" -f $hash)
    if ($resultLabel -eq '安装包') {
        Write-Host '  安装日志：%LocalAppData%\LambeeArt\setup.log' -ForegroundColor DarkGray
    }
    Write-Host $line -ForegroundColor DarkGray

    if ($OpenDist) {
        Start-Process -FilePath 'explorer.exe' -ArgumentList "/select,`"$($info.FullName)`""
    }
    exit 0
}
catch {
    $stopwatch.Stop()
    Write-Host ''
    Write-Host ("构建失败：{0}" -f $_.Exception.Message) -ForegroundColor Red
    Write-Host '常见原因：应用仍在运行占用 DLL；NuGet 还原失败（网络问题）；缺少 .NET 8 SDK。' -ForegroundColor DarkGray
    exit 1
}