# looklight 打包脚本：dotnet publish -> Inno Setup 编译安装包
#
# 用法（在仓库根目录执行）：
#   powershell -ExecutionPolicy Bypass -File .\package.ps1
#
# 版本号格式为 x.y.z.b：x.y.z 是发布版本，b 是构建号；每次打包自动把 b +1。
#
# 可选参数：
#   -FrameworkDependent  不内置 .NET 运行时，安装包更小，但目标机需安装 .NET 10 Desktop Runtime
#   -SkipPublish         跳过 dotnet publish，直接用现有的 artifacts\publish 编译安装包

[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
if ([string]::IsNullOrEmpty($root)) {
    $root = (Get-Location).Path
}

$project = Join-Path $root 'looklight\looklight.csproj'
$publishDir = Join-Path $root 'artifacts\publish'
$iss = Join-Path $root 'installer\looklight.iss'
$artifactsDir = Join-Path $root 'artifacts'
$issVersionPattern = '(?m)^(\s*#define\s+MyAppVersion\s+")(\d+)\.(\d+)\.(\d+)\.(\d+)(")'

function Get-IsccPath {
    $candidates = @(
        'C:\Program Files\Inno Setup 7\ISCC.exe',
        'D:\Program Files\Inno Setup 7\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        'D:\Program Files\Inno Setup 6\ISCC.exe',
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
    )

    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path) { return $path }
    }

    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    throw '未找到 ISCC.exe。请先安装 Inno Setup 6/7，或把 ISCC.exe 加入 PATH。'
}

function Read-IssVersion([string]$path) {
    $text = [System.IO.File]::ReadAllText($path)
    $match = [regex]::Match($text, $issVersionPattern)
    if (-not $match.Success) {
        throw "无法在 $path 中找到 #define MyAppVersion ""x.y.z.b""。"
    }

    $major = [int]$match.Groups[2].Value
    $minor = [int]$match.Groups[3].Value
    $patch = [int]$match.Groups[4].Value
    $build = [int]$match.Groups[5].Value

    return [pscustomobject]@{
        Text    = $text
        Match   = $match
        Version = "$major.$minor.$patch.$build"
        Next    = "$major.$minor.$patch.$($build + 1)"
    }
}

function Set-IssVersion([pscustomobject]$info, [string]$path, [string]$version) {
    $match = $info.Match
    $replacement = $match.Groups[1].Value + $version + $match.Groups[6].Value
    $updated = $info.Text.Remove($match.Index, $match.Length).Insert($match.Index, $replacement)

    # 原文件是 UTF-8 with BOM + CRLF，照原样写回，别让 Inno Setup 读到乱码
    [System.IO.File]::WriteAllText($path, $updated, [System.Text.UTF8Encoding]::new($true))
}

if (-not (Get-Command 'dotnet' -ErrorAction SilentlyContinue)) {
    throw '未找到 dotnet。请先安装 .NET 10 SDK。'
}

if (-not (Test-Path -LiteralPath $iss)) {
    throw "缺少安装脚本：$iss"
}

$versionInfo = Read-IssVersion $iss
$newVersion = $versionInfo.Next

if (-not $SkipPublish) {
    Write-Host "[1/3] 发布程序到 artifacts\publish（版本 $newVersion）..." -ForegroundColor Cyan

    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    $publishArgs = @(
        'publish', $project,
        '-c', 'Release',
        '-r', 'win-x64',
        '-o', $publishDir,
        "-p:Version=$newVersion",
        '-v', 'minimal',
        '--nologo'
    )

    if ($FrameworkDependent) {
        $publishArgs += @('--self-contained', 'false')
    }
    else {
        $publishArgs += @('--self-contained', 'true')
    }

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish 失败（退出码 $LASTEXITCODE）。"
    }
}
else {
    Write-Host "[1/3] 跳过发布，使用现有 artifacts\publish（安装包版本 $newVersion）。" -ForegroundColor Yellow
}

if (-not (Test-Path -LiteralPath (Join-Path $publishDir 'looklight.exe'))) {
    throw "发布目录中没有 looklight.exe：$publishDir（去掉 -SkipPublish 重新发布）。"
}

$versionWritten = $false
try {
    Write-Host "[2/3] 更新版本号 $($versionInfo.Version) -> $newVersion ..." -ForegroundColor Cyan
    Set-IssVersion $versionInfo $iss $newVersion
    $versionWritten = $true

    Write-Host '[3/3] 编译 Inno Setup 安装包 ...' -ForegroundColor Cyan

    # 清掉旧版本安装包，避免和这次产物混淆
    if (Test-Path -LiteralPath $artifactsDir) {
        Get-ChildItem -LiteralPath $artifactsDir -Filter 'looklight-*-setup.exe' -File -ErrorAction SilentlyContinue |
            Remove-Item -Force
    }

    $iscc = Get-IsccPath
    & $iscc $iss
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC 编译失败（退出码 $LASTEXITCODE）。"
    }

    $setup = Get-ChildItem -LiteralPath $artifactsDir -Filter 'looklight-*-setup.exe' -File |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1

    if (-not $setup) {
        throw '编译结束但没找到安装包，请检查 artifacts 目录。'
    }

    $sizeMb = [math]::Round($setup.Length / 1MB, 1)
    Write-Host ''
    Write-Host '打包完成：' -ForegroundColor Green
    Write-Host "  版本：$newVersion"
    Write-Host "  $($setup.FullName)"
    Write-Host "  大小：$sizeMb MB"
}
catch {
    if ($versionWritten) {
        [System.IO.File]::WriteAllText($iss, $versionInfo.Text, [System.Text.UTF8Encoding]::new($true))
        Write-Warning "打包失败，版本号已恢复为 $($versionInfo.Version)。"
    }
    throw
}
