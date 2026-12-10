# looklight 打包脚本：dotnet publish -> Inno Setup 编译安装包
#
# 用法（在仓库根目录执行）：
#   powershell -ExecutionPolicy Bypass -File .\package.ps1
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

function Get-IsccPath {
    $candidates = @(
        'C:\Program Files\Inno Setup 7\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
    )

    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path) { return $path }
    }

    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    throw '未找到 ISCC.exe。请先安装 Inno Setup 6/7，或把 ISCC.exe 加入 PATH。'
}

if (-not (Get-Command 'dotnet' -ErrorAction SilentlyContinue)) {
    throw '未找到 dotnet。请先安装 .NET 10 SDK。'
}

if (-not (Test-Path -LiteralPath $iss)) {
    throw "缺少安装脚本：$iss"
}

if (-not $SkipPublish) {
    Write-Host '[1/2] 发布程序到 artifacts\publish ...' -ForegroundColor Cyan

    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    $publishArgs = @(
        'publish', $project,
        '-c', 'Release',
        '-r', 'win-x64',
        '-o', $publishDir,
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
    Write-Host '[1/2] 跳过发布，使用现有 artifacts\publish。' -ForegroundColor Yellow
}

if (-not (Test-Path -LiteralPath (Join-Path $publishDir 'looklight.exe'))) {
    throw "发布目录中没有 looklight.exe：$publishDir（去掉 -SkipPublish 重新发布）。"
}

Write-Host '[2/2] 编译 Inno Setup 安装包 ...' -ForegroundColor Cyan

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
Write-Host "  $($setup.FullName)"
Write-Host "  大小：$sizeMb MB"
