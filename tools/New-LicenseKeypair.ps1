<#
.SYNOPSIS
  Creates a fresh RSA-2048 key pair for ALLAM ERP licensing.

.DESCRIPTION
  Run this ONCE on the protected machine that will issue licenses (not on a build agent,
  not in the repository). It writes:
    - license-private-key.pem : the signing key. Never share, never commit, never put in an installer.
    - license-public-key.pem  : copy this file to src/AllamErp.Infrastructure/Licensing/ and rebuild.

  Store the private key in a password manager or an encrypted vault, and keep an offline copy
  as the recovery copy. If it is lost, already-issued licenses keep working, but no new license
  can be issued until a new key pair is created and the app is rebuilt.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools/New-LicenseKeypair.ps1 -OutFolder D:\AllamKeys
#>
param(
    [string]$OutFolder = "$HOME\AllamERP-Keys",
    [string]$Passphrase = ""
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $OutFolder | Out-Null

$rsa = [System.Security.Cryptography.RSA]::Create(2048)
$privatePem = $rsa.ExportPkcs8PrivateKeyPem()
$publicPem = $rsa.ExportSubjectPublicKeyInfoPem()
$rsa.Dispose()

$privatePath = Join-Path $OutFolder "license-private-key.pem"
$publicPath = Join-Path $OutFolder "license-public-key.pem"

if ($Passphrase -ne "") {
    $encrypted = $privatePem | openssl pkcs8 -topk8 -v2 aes-256-cbc -passout "pass:$Passphrase"
    Set-Content -Path $privatePath -Value $encrypted -Encoding ascii -NoNewline
} else {
    Set-Content -Path $privatePath -Value $privatePem -Encoding ascii -NoNewline
}

Set-Content -Path $publicPath -Value $publicPem -Encoding ascii -NoNewline

$der = [System.Security.Cryptography.RSA]::Create()
$der.ImportFromPem($publicPem)
$fingerprint = [System.Convert]::ToHexString(
    [System.Security.Cryptography.SHA256]::HashData($der.ExportSubjectPublicKeyInfo())).ToLowerInvariant()
$der.Dispose()

Write-Host "private key : $privatePath"
Write-Host "public key  : $publicPath"
Write-Host "fingerprint : $fingerprint"
Write-Host ""
Write-Host "Next: copy license-public-key.pem to src/AllamErp.Infrastructure/Licensing/ and push (CI rebuilds)."
Write-Host "Keep the private key offline plus one encrypted backup. Never commit it."
