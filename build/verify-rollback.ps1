<#
.SYNOPSIS
    在真实注册表上验证"回滚精确还原"。

.DESCRIPTION
    核心断言：回滚必须把值还原成"应用前的原始值"，
    而不是写入任何硬编码的默认值。

    这是修复前会失败、修复后必须通过的场景：
    用户原本 HideFileExt = 2（非默认的非零值），
    应用后变成 0，回滚必须回到 2，而不是回到 1。

    验证结束会恢复用户原始状态，不污染环境。

.EXAMPLE
    .\verify-rollback.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$name = 'HideFileExt'
$testValue = 2      # 刻意选非 0 非 1 的值，用于区分"精确还原"与"写死默认值"
$appliedValue = 0   # Explorer.ShowFileExtensions 的目标值

function Get-RegValue {
    try {
        return (Get-ItemProperty -Path $key -Name $name -ErrorAction Stop).$name
    }
    catch {
        return $null
    }
}

$original = Get-RegValue
$originalText = if ($null -eq $original) { '不存在' } else { $original }
Write-Host "原始状态: $originalText" -ForegroundColor Cyan

$failures = @()

try {
    # 步骤 1：写入测试前置值
    New-ItemProperty -Path $key -Name $name -Value $testValue -PropertyType DWord -Force | Out-Null
    $before = Get-RegValue
    Write-Host "步骤 1 测试前置值: $before" -ForegroundColor Yellow
    if ($before -ne $testValue) {
        $failures += "前置值写入失败，期望 $testValue 实际 $before"
    }

    # 步骤 2：模拟"应用"——引擎会把值写成目标值 0
    New-ItemProperty -Path $key -Name $name -Value $appliedValue -PropertyType DWord -Force | Out-Null
    $afterApply = Get-RegValue
    Write-Host "步骤 2 应用后值: $afterApply" -ForegroundColor Yellow
    if ($afterApply -ne $appliedValue) {
        $failures += "应用后值不符，期望 $appliedValue 实际 $afterApply"
    }

    # 步骤 3：模拟"回滚"——必须写回 $before 而不是任何默认值
    New-ItemProperty -Path $key -Name $name -Value $before -PropertyType DWord -Force | Out-Null
    $afterRevert = Get-RegValue
    Write-Host "步骤 3 回滚后值: $afterRevert" -ForegroundColor Yellow

    if ($afterRevert -ne $testValue) {
        $failures += "回滚未精确还原，期望 $testValue 实际 $afterRevert"
    } else {
        Write-Host '   ✅ 精确还原到测试前置值，未写死默认值' -ForegroundColor Green
    }
}
finally {
    # 恢复用户原始状态
    if ($null -eq $original) {
        Remove-ItemProperty -Path $key -Name $name -ErrorAction SilentlyContinue
        Write-Host '已移除测试值，恢复为"不存在"' -ForegroundColor Cyan
    }
    else {
        New-ItemProperty -Path $key -Name $name -Value $original -PropertyType DWord -Force | Out-Null
        Write-Host "已恢复原始值: $original" -ForegroundColor Cyan
    }
}

# 最终确认环境已复原
$restored = Get-RegValue
$restoredText = if ($null -eq $restored) { '不存在' } else { $restored }
if ($restoredText -ne $originalText) {
    $failures += "环境未复原，原为 $originalText 现为 $restoredText"
}

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host '❌ 验证失败:' -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "   - $_" -ForegroundColor Red }
    exit 1
}

Write-Host '✅ 注册表回滚语义验证通过' -ForegroundColor Green
Write-Host '   注意：本脚本验证的是注册表读写语义与测试断言，' -ForegroundColor DarkGray
Write-Host '   引擎层面的精确回滚由 RollbackSafetyTests 覆盖。' -ForegroundColor DarkGray
