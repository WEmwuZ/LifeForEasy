<#
.SYNOPSIS
    生成未签名的 MSIX 包。

.DESCRIPTION
    MSIX 由微软商店代签名，本地打包无需自购代码签名证书。
    本脚本只产出待提交的 .msix，不执行任何签名操作。

    关键点：必须通过 dotnet publish 并带上 PublishAppxPackage=true，
    打包链路才会启动（见 MSIX.Packaging.targets 中 _GenerateMsixPackage
    的判定条件）。用 msbuild -t:GenerateMsixPackage 会因为清单未复制
    到发布目录而失败。
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('x64', 'x86', 'ARM64')]
    [string]$Platform = 'x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$appProj = Join-Path $root 'src\LifeForEasy.App.WinUI'
$publishDir = Join-Path $appProj "bin\publish\$Platform"
$outputDir = Join-Path $root 'artifacts\msix'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$rid = "win-$($Platform.ToLowerInvariant())"

if (Test-Path $outputDir) {
    Remove-Item $outputDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

Write-Host "==> 发布并打包 ($Configuration / $Platform)" -ForegroundColor Cyan
& $dotnet publish $appProj `
    -c $Configuration `
    -p:Platform=$Platform `
    -p:RuntimeIdentifier=$rid `
    -p:PublishAppxPackage=true `
    -p:AppxPackageDir=$outputDir `
    -p:AppxBundle=Never `
    -p:AppxPackageSigningEnabled=false `
    -o $publishDir `
    --nologo
if ($LASTEXITCODE -ne 0) { throw 'MSIX 打包失败' }

# 打包产物落在 <AppxPackageDir>\<名称>_<版本>_<平台>_Test\ 下。
$msix = Get-ChildItem $outputDir -Recurse -Filter '*.msix' | Select-Object -First 1
if (-not $msix) { throw '未找到生成的 .msix' }

Write-Host '==> 产物：' -ForegroundColor Green
Write-Host ("    {0}" -f $msix.FullName)
Write-Host ("    大小 {0:N2} MB" -f ($msix.Length / 1MB))

# 便于后续步骤定位路径
$msix.FullName | Set-Content (Join-Path $outputDir 'msix-path.txt') -Encoding UTF8
