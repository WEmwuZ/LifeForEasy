<#
.SYNOPSIS
    把深度项改成"非预期结果"，用于测试提权执行链路。

.DESCRIPTION
    背景：深度项在"已是目标值"时会显示为"已应用"，默认不勾选，
    因此无法触发执行，也就看不到 UAC 弹窗。

    本脚本把三项深度配置改成非目标值，使你回到"未应用"状态，
    从而能在界面上勾选并触发真实的提权写入。

    三项都在 HKLM，所以脚本会自我提权。
    改动前会把原始状态备份到 json，随时可用 -Restore 还原。

    · 改动内容均为可逆的显示/策略开关
    · 不触碰 Defender、UAC、Windows Update、防火墙等安全组件

.PARAMETER Break
    把深度项改成非目标值（制造"未应用"状态）。

.PARAMETER Restore
    从备份恢复原始状态。

.PARAMETER Status
    只查看当前状态，不做任何改动。默认行为。

.EXAMPLE
    .\set-unexpected-state.ps1 -Status
    .\set-unexpected-state.ps1 -Break
    .\set-unexpected-state.ps1 -Restore
#>
[CmdletBinding()]
param(
    [switch]$Break,
    [switch]$Restore,
    [switch]$Status,
    [switch]$ElevatedChild
)

$ErrorActionPreference = 'Stop'

# ── 深度项定义 ────────────────────────────────────────────────
# TargetValue 是 LifeForEasy 里 DeepSystemTweaks 的目标值；
# BrokenValue 是刻意制造的"非目标值"，用来触发"未应用"。
$items = @(
    @{
        Id            = 'DeepSystem.HideSyncCenterNotifications'
        Path          = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer'
        Name          = 'NoSyncCenter'
        TargetValue   = 1
        BrokenValue   = 0
        Description   = '隐藏同步中心通知'
    },
    @{
        Id            = 'DeepSystem.LimitDiagnosticData'
        Path          = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection'
        Name          = 'AllowTelemetry'
        TargetValue   = 1
        BrokenValue   = 3
        Description   = '诊断数据限制为"仅必需"'
    },
    @{
        Id            = 'DeepSystem.DisableWebSearchInStart'
        Path          = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search'
        Name          = 'ConnectedSearchUseWeb'
        TargetValue   = 0
        BrokenValue   = 1
        Description   = '关闭开始菜单的联网搜索'
    }
)

$backupPath = Join-Path $PSScriptRoot 'deep-state-backup.json'

# 提权子进程把状态快照写到这里，父进程读回来显示，
# 避免"子窗口关太快看不到结果"。
$statusReportPath = Join-Path $PSScriptRoot 'deep-state-report.txt'

$isElevatedChild = $ElevatedChild

# ── 自我提权 ──────────────────────────────────────────────────
function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

$needsWrite = $Break -or $Restore

if ($needsWrite -and -not (Test-IsAdmin)) {
    Write-Host '需要管理员权限写 HKLM，正在提权…' -ForegroundColor Yellow
    Write-Host '（会弹出 UAC，请点"是"）' -ForegroundColor Yellow

    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($Break)   { $argList += '-Break' }
    if ($Restore) { $argList += '-Restore' }

    # 用命令行参数而不是环境变量标记子进程：
    # Start-Process -Verb RunAs 会新建登录会话，不继承父进程环境变量。
    $argList += '-ElevatedChild'

    try {
        # 不用 -Wait：等待会让调用方挂起到用户手动关闭提权窗口为止，
        # 从集成终端或脚本里调用时表现为"卡住"。
        # 改用轮询进程存在性，超时后提示手动检查结果。
        $proc = Start-Process -FilePath 'pwsh.exe' -ArgumentList $argList -Verb RunAs -PassThru

        $deadline = (Get-Date).AddSeconds(120)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 400
            if ($proc.HasExited) { break }
        }

        if (-not $proc.HasExited) {
            Write-Host '提权进程仍在运行，请手动确认结果。' -ForegroundColor Yellow
            exit 0
        }

        # 子进程已退出，把它的状态快照读回来显示，
        # 这样即使提权窗口一闪而过也能看到结果。
        if (Test-Path $statusReportPath) {
            Write-Host ''
            Get-Content $statusReportPath -Encoding UTF8 | ForEach-Object { Write-Host $_ }
            Remove-Item $statusReportPath -Force -ErrorAction SilentlyContinue
        }

        exit 0
    }
    catch {
        $native = 0
        if ($_.Exception.InnerException) { $native = $_.Exception.InnerException.NativeErrorCode }
        if ($native -eq 1223) {
            Write-Host '已取消提权，未做任何改动。' -ForegroundColor Red
        }
        else {
            Write-Host "提权失败：$($_.Exception.Message)" -ForegroundColor Red
        }
        exit 1
    }
}

# ── 读取当前值 ────────────────────────────────────────────────
function Get-CurrentValue {
    param([string]$Path, [string]$Name)

    if (-not (Test-Path $Path)) { return $null }
    try {
        return (Get-ItemProperty -Path $Path -Name $Name -ErrorAction Stop).$Name
    }
    catch {
        return $null
    }
}

function Format-Value {
    param($Value)
    if ($null -eq $Value) { return '不存在' }
    return $Value
}

# ── 状态查看 ──────────────────────────────────────────────────
function Show-Status {
    $lines = [System.Collections.Generic.List[string]]::new()

    $lines.Add('')
    $lines.Add('深度项当前状态')
    $lines.Add('──────────────────────────────────────────────────────')

    $allApplied = $true

    foreach ($item in $items) {
        $current = Get-CurrentValue -Path $item.Path -Name $item.Name
        $currentText = Format-Value $current

        if ($null -eq $current) {
            $state = '未应用（值不存在）'
            $stateColor = 'Yellow'
            $allApplied = $false
        }
        elseif ($current -eq $item.TargetValue) {
            $state = '已应用'
            $stateColor = 'Green'
        }
        else {
            $state = '未应用（值不同）'
            $stateColor = 'Yellow'
            $allApplied = $false
        }

        Write-Host "  $($item.Id)" -ForegroundColor DarkGray
        Write-Host "    $($item.Description)"
        Write-Host "    当前=$currentText  目标=$($item.TargetValue)  → " -NoNewline
        Write-Host $state -ForegroundColor $stateColor

        $lines.Add("  $($item.Id)")
        $lines.Add("    $($item.Description)")
        $lines.Add("    当前=$currentText  目标=$($item.TargetValue)  → $state")
    }

    Write-Host '──────────────────────────────────────────────────────'
    $lines.Add('──────────────────────────────────────────────────────')

    if ($allApplied) {
        Write-Host '三项都已是目标值 → 界面会显示"已应用"，默认不勾选。' -ForegroundColor Yellow
        Write-Host '想测执行链路，运行：' -ForegroundColor Yellow
        Write-Host '    .\set-unexpected-state.ps1 -Break' -ForegroundColor White
        $lines.Add('三项都已是目标值 → 界面会显示"已应用"，默认不勾选。')
        $lines.Add('想测执行链路，运行： .\set-unexpected-state.ps1 -Break')
    }
    else {
        Write-Host '已有项处于"未应用"状态 → 界面里可以勾选并触发提权。' -ForegroundColor Green
        Write-Host '测完记得还原：' -ForegroundColor DarkGray
        Write-Host '    .\set-unexpected-state.ps1 -Restore' -ForegroundColor White
        $lines.Add('已有项处于"未应用"状态 → 界面里可以勾选并触发提权。')
        $lines.Add('测完记得还原： .\set-unexpected-state.ps1 -Restore')
    }
    Write-Host ''
    $lines.Add('')

    # 提权子进程写报告，父进程读回显示（子窗口关太快看不到结果）。
    if ($isElevatedChild) {
        try {
            Set-Content -Path $statusReportPath -Value ($lines -join "`r`n") -Encoding UTF8
        }
        catch {
            # 写报告失败不影响主流程。
        }
    }
}

# ── 制造非预期状态 ────────────────────────────────────────────
function Invoke-Break {
    Write-Host ''
    Write-Host '把深度项改成非目标值…' -ForegroundColor Cyan

    # 先备份，只在备份不存在时创建，避免覆盖掉真正的原始状态
    if (-not (Test-Path $backupPath)) {
        $backup = @{
            CreatedAt = (Get-Date).ToString('o')
            Items     = @()
        }

        foreach ($item in $items) {
            $current = Get-CurrentValue -Path $item.Path -Name $item.Name
            $backup.Items += @{
                Id        = $item.Id
                Path      = $item.Path
                Name      = $item.Name
                Existed   = ($null -ne $current)
                Value     = $current
            }
        }

        $backup | ConvertTo-Json -Depth 6 | Set-Content -Path $backupPath -Encoding UTF8
        Write-Host "  已备份原始状态 → $backupPath" -ForegroundColor DarkGray
    }
    else {
        Write-Host "  备份已存在，沿用 → $backupPath" -ForegroundColor DarkGray
    }

    foreach ($item in $items) {
        try {
            if (-not (Test-Path $item.Path)) {
                New-Item -Path $item.Path -Force | Out-Null
            }

            New-ItemProperty -Path $item.Path -Name $item.Name -Value $item.BrokenValue `
                             -PropertyType DWord -Force | Out-Null

            Write-Host "  ✓ $($item.Id) 设为 $($item.BrokenValue)" -ForegroundColor Green
        }
        catch {
            Write-Host "  ✗ $($item.Id) 失败：$($_.Exception.Message)" -ForegroundColor Red
        }
    }

    Show-Status

    Write-Host '下一步：' -ForegroundColor Cyan
    Write-Host '  1. 启动应用：.\build\launch-test.ps1' -ForegroundColor White
    Write-Host '  2. 进「初始化」→ 第 5 步「深度系统项」' -ForegroundColor White
    Write-Host '  3. 此时三项应显示为可勾选，勾上后点「应用更改」' -ForegroundColor White
    Write-Host '  4. 应弹出 UAC，点"是"，完成后状态变回"已应用"' -ForegroundColor White
    Write-Host '  5. 测完还原：.\build\set-unexpected-state.ps1 -Restore' -ForegroundColor White
    Write-Host ''
}

# ── 恢复原始状态 ──────────────────────────────────────────────
function Invoke-Restore {
    Write-Host ''

    if (-not (Test-Path $backupPath)) {
        Write-Host '找不到备份文件，无法自动还原。' -ForegroundColor Red
        Write-Host "预期位置：$backupPath" -ForegroundColor DarkGray
        Write-Host ''
        Write-Host '手动还原方式（把三项设回目标值即可）：' -ForegroundColor Yellow
        foreach ($item in $items) {
            Write-Host "  Set-ItemProperty -Path '$($item.Path)' -Name '$($item.Name)' -Value $($item.TargetValue)"
        }
        exit 1
    }

    $backup = Get-Content $backupPath -Raw -Encoding UTF8 | ConvertFrom-Json
    Write-Host "从备份还原（备份时间：$($backup.CreatedAt)）" -ForegroundColor Cyan

    foreach ($entry in $backup.Items) {
        try {
            if ($entry.Existed) {
                if (-not (Test-Path $entry.Path)) {
                    New-Item -Path $entry.Path -Force | Out-Null
                }
                New-ItemProperty -Path $entry.Path -Name $entry.Name -Value $entry.Value `
                                 -PropertyType DWord -Force | Out-Null
                Write-Host "  ✓ $($entry.Id) 恢复为 $($entry.Value)" -ForegroundColor Green
            }
            else {
                Remove-ItemProperty -Path $entry.Path -Name $entry.Name -ErrorAction SilentlyContinue
                Write-Host "  ✓ $($entry.Id) 恢复为'不存在'" -ForegroundColor Green
            }
        }
        catch {
            Write-Host "  ✗ $($entry.Id) 失败：$($_.Exception.Message)" -ForegroundColor Red
        }
    }

    Show-Status

    Write-Host "备份文件保留在：$backupPath" -ForegroundColor DarkGray
    Write-Host '确认还原无误后可手动删除。' -ForegroundColor DarkGray
    Write-Host ''
}

# ── 主流程 ────────────────────────────────────────────────────
if ($Restore) {
    Invoke-Restore
}
elseif ($Break) {
    Invoke-Break
}
else {
    Show-Status
}
