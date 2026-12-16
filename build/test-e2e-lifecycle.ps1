<#
.SYNOPSIS
    LifeForEasy 全流程测试脚本（唯一的一套）。

.DESCRIPTION
    按计划书的约定，本项目只维护这一套全流程脚本。
    冒烟测试仅在里程碑被声明完成时执行，不在此脚本中重复展开。

    覆盖链路：构建 → 单元测试 → 包体检查。
    涉及真实系统变更的项（跳过弹窗、向导、悬浮窗三态）在 M3/M8
    交付后追加到本脚本。
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$script:failures = @()

function Step([string]$name, [scriptblock]$body) {
    Write-Host "--- $name" -ForegroundColor Cyan
    try {
        & $body
        if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) {
            throw "退出码 $LASTEXITCODE"
        }
        Write-Host "    OK" -ForegroundColor Green
    }
    catch {
        Write-Host "    FAIL: $_" -ForegroundColor Red
        $script:failures += $name
    }
}

Push-Location $root
try {
    Step '构建' {
        & $dotnet build 'LifeForEasy.slnx' -c $Configuration --nologo
    }

    Step '内核测试' {
        & $dotnet run --project 'tests\LifeForEasy.Tests\LifeForEasy.Tests.csproj' -c $Configuration --no-launch-profile
    }

    Step '纵向切片：检测→应用→回滚' {
        # 该断言已由 TweakEngineTests 覆盖，此处只做存在性确认。
        $testFile = Join-Path $root 'tests\LifeForEasy.Tests\TweakEngineTests.cs'
        if (-not (Test-Path $testFile)) { throw '缺少纵向切片测试' }
        Write-Host '    已由 TweakEngineTests 覆盖'
    }
}
finally {
    Pop-Location
}

if ($script:failures.Count -gt 0) {
    Write-Host "失败步骤: $($script:failures -join ', ')" -ForegroundColor Red
    exit 1
}

Write-Host '全流程通过' -ForegroundColor Green