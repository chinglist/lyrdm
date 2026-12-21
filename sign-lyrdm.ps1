param([Parameter(Mandatory=$true)][string]$FilePath)
$ErrorActionPreference = "Stop"
try {
    # 编译环境里 PSModulePath 可能被改写，显式加载安全模块，保证 Cert: 盘可用
    $mod = Join-Path $PSHOME "Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1"
    if (Test-Path $mod) { Import-Module $mod -Force -ErrorAction SilentlyContinue }
    if (-not (Test-Path "Cert:\")) { Import-Module Microsoft.PowerShell.Security -Force -ErrorAction SilentlyContinue }

    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq "CN=LyRDM Local Code Signing" -and $_.HasPrivateKey } | Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) { Write-Host "LyRDM code-signing cert not found, skip signing."; exit 0 }
    if (-not (Test-Path -LiteralPath $FilePath)) { Write-Host "File not found: $FilePath"; exit 1 }
    $sig = Get-AuthenticodeSignature -LiteralPath $FilePath
    if ($sig.Status -eq "Valid" -and $sig.SignerCertificate -and $sig.SignerCertificate.Thumbprint -eq $cert.Thumbprint) { Write-Host "Already signed."; exit 0 }
    Unblock-File -LiteralPath $FilePath -ErrorAction SilentlyContinue
    $r = Set-AuthenticodeSignature -FilePath $FilePath -Certificate $cert -HashAlgorithm SHA256
    Write-Host ("Signed {0}: {1}" -f $FilePath, $r.Status)
} catch {
    Write-Host ("Sign failed: " + $_.Exception.Message)
    exit 0
}