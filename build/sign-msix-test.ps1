<#
.SYNOPSIS
    生成自签名测试证书并给 MSIX 签名，用于本机旁加载测试。

.DESCRIPTION
    本机没有代码签名证书时，安装 .msix 会被拒绝（证书未受信任 / 清单 Publisher
    与证书 Subject 不匹配）。本脚本解决这两个问题：

      1. 生成自签名证书，Subject 与 Package.appxmanifest 的 Publisher 严格一致；
      2. 用该证书给 MSIX 签名；
      3. 给出把证书导入"受信任的根证书颁发机构"的命令。

    注意：这条路径只用于本机测试。
    上架微软商店走 MSIX 提交时，签名由微软完成，本证书完全不参与。

    导入受信任存储需要管理员权限；导入当前用户的受信任存储通常不需要。
    另外还需要开启"开发者模式"或"旁加载应用"才能安装。

.EXAMPLE
    .\sign-msix-test.ps1                 # 生成证书 + 签名 + 提示后续步骤
    .\sign-msix-test.ps1 -ImportCert     # 额外把证书导入当前用户受信任根
#>
[CmdletBinding()]
param(
    [string]$MsixPath,

    [switch]$ImportCert
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$certDir = Join-Path $root 'artifacts\cert'
$manifest = Join-Path $root 'src\LifeForEasy.App.WinUI\Package.appxmanifest'
$signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'

New-Item -ItemType Directory -Force -Path $certDir | Out-Null

if (-not (Test-Path $signtool)) {
    throw "未找到 signtool：$signtool"
}

# 从清单读取 Publisher，确保证书 Subject 完全一致。
$publisher = ([xml]([System.IO.File]::ReadAllText($manifest))).Package.Identity.Publisher
Write-Host "清单 Publisher: $publisher" -ForegroundColor DarkGray

# 复用或创建证书
$cert = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Subject -eq $publisher } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    Write-Host '==> 创建自签名测试证书' -ForegroundColor Cyan
    $cert = New-SelfSignedCertificate `
        -Type Custom `
        -Subject $publisher `
        -KeyUsage DigitalSignature `
        -FriendlyName 'LifeForEasy Test Signing' `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}

Write-Host "证书指纹: $($cert.Thumbprint)" -ForegroundColor DarkGray

$cerPath = Join-Path $certDir 'LifeForEasy-Test.cer'
[System.IO.File]::WriteAllBytes(
    $cerPath,
    $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
Write-Host "已导出公钥证书: $cerPath" -ForegroundColor DarkGray

if ($ImportCert) {
    Write-Host '==> 导入当前用户受信任根' -ForegroundColor Cyan
    Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\CurrentUser\Root' | Out-Null
    Write-Host '已导入 Cert:\CurrentUser\Root' -ForegroundColor Green
}

# 定位待签名 MSIX
if (-not $MsixPath) {
    $MsixPath = Get-ChildItem (Join-Path $root 'artifacts\msix') -Recurse -Filter '*.msix' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

if (-not $MsixPath -or -not (Test-Path $MsixPath)) {
    throw '未找到 .msix，请先运行 package-msix.ps1'
}

Write-Host "==> 签名 $MsixPath" -ForegroundColor Cyan
& $signtool sign /fd SHA256 /a /sha1 $cert.Thumbprint $MsixPath
if ($LASTEXITCODE -ne 0) { throw '签名失败' }

& $signtool verify /pa /v $MsixPath | Select-Object -Last 5

Write-Host ''
Write-Host '后续步骤：' -ForegroundColor Yellow
Write-Host '1. 开启开发者模式（设置 → 系统 → 开发者选项 → 开发人员模式）'
Write-Host '   或开启旁加载：设置 → 应用 → 高级应用设置 → 旁加载应用'
Write-Host '2. 信任证书（若未使用 -ImportCert），管理员 PowerShell 执行：'
Write-Host "   Import-Certificate -FilePath `"$cerPath`" -CertStoreLocation Cert:\LocalMachine\Root"
Write-Host '3. 安装：'
Write-Host "   Add-AppxPackage -Path `"$MsixPath`""
Write-Host ''
Write-Host '若不想开开发者模式、也不想碰证书，直接用 build\launch-test.ps1 非打包运行。' -ForegroundColor DarkGray
