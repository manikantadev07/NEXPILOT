<#
.SYNOPSIS
  Official Windows Code Signing & MSIX packaging helper for NexPilot.
  Never bypasses SmartScreen or Smart App Control — uses authentic certificates (signtool.exe)
  or prepares an MSIX layout for Microsoft Store submission (where Microsoft signs automatically).

.PARAMETER PfxPath
  Path to an OV/EV Code Signing .pfx certificate (never commit .pfx files to Git).
.PARAMETER PfxPasswordEnv
  Name of the environment variable holding the certificate password (default: NEXPILOT_CERT_PASSWORD).
.PARAMETER TimestampUrl
  RFC 3161 timestamp server URL.
#>
param(
    [string]$AppDir = "artifacts\app_v18_7",
    [string]$InstallerExe = "artifacts\installer_v18_7\NexPilot-Setup.exe",
    [string]$PfxPath = $env:NEXPILOT_CERT_PFX,
    [string]$PfxPasswordEnv = "NEXPILOT_CERT_PASSWORD",
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

$signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $signtool) {
    $kitRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $kitRoot) {
        $signtool = Get-ChildItem $kitRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
    }
}

if ([string]::IsNullOrWhiteSpace($PfxPath) -or -not (Test-Path $PfxPath)) {
    Write-Host "No Code Signing certificate (.pfx) provided."
    Write-Host "To remove Windows SmartScreen / Smart App Control blocks legitimately:"
    Write-Host "  1) Publish NexPilot via Microsoft Store (MSIX) using packaging\msix\AppxManifest.xml — Microsoft signs automatically."
    Write-Host "  2) Or obtain an Azure Trusted Signing / OV / EV Code Signing certificate and set NEXPILOT_CERT_PFX + $PfxPasswordEnv."
    exit 1
}

if (-not $signtool) {
    throw "signtool.exe not found. Install the Windows SDK Signing Tools."
}

$certPass = [Environment]::GetEnvironmentVariable($PfxPasswordEnv)
if ([string]::IsNullOrEmpty($certPass)) {
    throw "Environment variable '$PfxPasswordEnv' is empty. Refusing to prompt or hardcode passwords."
}

foreach ($target in @((Join-Path $AppDir "NexPilot.exe"), $InstallerExe)) {
    if (-not (Test-Path $target)) {
        Write-Warning "Skipping missing file: $target"
        continue
    }
    Write-Host "Signing $target ..."
    & $signtool sign /fd SHA256 /tr $TimestampUrl /td SHA256 /f $PfxPath /p $certPass $target
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $target" }
    & $signtool verify /pa /v $target
    if ($LASTEXITCODE -ne 0) { throw "signtool verify failed for $target" }
}

Write-Host "Signing completed and verified."
