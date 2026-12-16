<#
.SYNOPSIS
    非打包模式直接运行 LifeForEasy，用于本机自测。

.DESCRIPTION
    本机没有代码签名证书、未开启开发者模式（非管理员）时，
    安装 .msix 必然失败。本脚本绕开整个 MSIX 安装与签名校验，
    把程序编译成普通 exe 直接启动。

    前提：Windows App Runtime 2.7 已安装（本机已有 2.7.2）。
    缺失时脚本会给出提示。

    这是开发自测通道，不是分发方式。上架仍走已签名的 MSIX。

.EXAMPLE
    .\launch-test.ps1                    # Debug 编译并启动
    .\launch-test.ps1 -Configuration Release
    .\launch-test.ps1 -NoBuild           # 跳过编译，直接启动上次产物
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$appProj = Join-Path $root 'src\LifeForEasy.App.WinUI\LifeForEasy.App.WinUI.csproj'
$exe = Join-Path $root "src\LifeForEasy.App.WinUI\bin\$Configuration\net10.0-windows10.0.26100.0\win-x64\LifeForEasy.App.WinUI.exe"

# Windows App Runtime 是非打包运行的前提，先查再跑。
# 包名形如 Microsoft.WindowsAppRuntime.2，版本号在 Version 属性上。
$runtime = Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.*' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -eq 'Microsoft.WindowsAppRuntime.2' } |
    Sort-Object Version -Descending |
    Select-Object -First 1

if (-not $runtime) {
    Write-Warning '未检测到 Windows App Runtime 2。非打包运行会因引导失败而无法启动。'
    Write-Warning '可安装运行时后重试：winget install --id Microsoft.WindowsAppRuntime.2'
}
else {
    Write-Host "Windows App Runtime: $($runtime.Version)" -ForegroundColor DarkGray
}

if (-not $NoBuild) {
    Write-Host "==> 编译（非打包模式，$Configuration）" -ForegroundColor Cyan
    & $dotnet build $appProj -c $Configuration -p:UnpackagedTest=true --nologo
    if ($LASTEXITCODE -ne 0) { throw '编译失败' }
}

if (-not (Test-Path $exe)) {
    throw "未找到可执行文件：$exe"
}

Write-Host "==> 启动 $exe" -ForegroundColor Cyan
$proc = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 2

if ($proc.HasExited) {
    Write-Host "进程已退出，退出码 $($proc.ExitCode)" -ForegroundColor Red
    Write-Host '常见原因：' -ForegroundColor Yellow
    Write-Host '  - 缺少 Windows App Runtime（见上方警告）'
    Write-Host '  - XAML 资源路径异常（非打包模式下 ms-appx:/// 解析可能与打包模式不同）'
    exit 1
}

$proc.WaitForInputIdle(5000) | Out-Null
Write-Host "==> 已启动，PID $($proc.Id)，窗口标题：$($proc.MainWindowTitle)" -ForegroundColor Green
Write-Host '关闭程序窗口即可结束测试。' -ForegroundColor DarkGray
