<#
.SYNOPSIS
    LifeForEasy 构建脚本。

.DESCRIPTION
    执行还原、编译、测试，并按需生成 MSIX 包。
    全部使用免费工具链，不产生任何费用。

.EXAMPLE
    .\build.ps1                  # 编译并跑测试
    .\build.ps1 -Configuration Release -PackageMsix
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [ValidateSet('x64', 'x86', 'ARM64')]
    [string]$Platform = 'x64',

    [switch]$SkipTests,

    [switch]$PackageMsix
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'

if (-not (Test-Path $dotnet)) {
    throw "未找到 .NET SDK：$dotnet"
}

Push-Location $root
try {
    Write-Host "==> 还原" -ForegroundColor Cyan
    & $dotnet restore 'LifeForEasy.slnx' --nologo
    if ($LASTEXITCODE -ne 0) { throw '还原失败' }

    Write-Host "==> 编译 ($Configuration / $Platform)" -ForegroundColor Cyan
    & $dotnet build 'LifeForEasy.slnx' -c $Configuration -p:Platform=$Platform --nologo
    if ($LASTEXITCODE -ne 0) { throw '编译失败' }

    # 无障碍校验：所有文字组合必须 >= 4.5:1
    Write-Host '==> 对比度审计' -ForegroundColor Cyan
    & $dotnet run --project 'tools\ContrastAudit\ContrastAudit.csproj' -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw '对比度审计未通过，存在低于 4.5:1 的组合' }

    if (-not $SkipTests) {
        Write-Host '==> 测试' -ForegroundColor Cyan
        # VSTest 的 testhost 在受限环境中无法访问父进程句柄，
        # 因此直接以 Microsoft.Testing.Platform 方式运行测试程序。
        & $dotnet run --project 'tests\LifeForEasy.Tests\LifeForEasy.Tests.csproj' -c $Configuration --no-launch-profile
        if ($LASTEXITCODE -ne 0) { throw '测试失败' }
    }

    if ($PackageMsix) {
        Write-Host '==> 生成 MSIX' -ForegroundColor Cyan
        & (Join-Path $PSScriptRoot 'package-msix.ps1') -Configuration $Configuration -Platform $Platform
        if ($LASTEXITCODE -ne 0) { throw 'MSIX 打包失败' }
    }

    Write-Host '==> 完成' -ForegroundColor Green
}
finally {
    Pop-Location
}