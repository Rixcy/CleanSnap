<#
.SYNOPSIS
Generates ready-to-submit winget manifests (Schema 1.6.0) for Rixcy.CleanSnap
from a published GitHub Release tag (or local installer SHA-256).

.EXAMPLE
.\installer\generate-winget-manifests.ps1 -Version 1.0.0 -InstallerSha256 <SHA256>
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $false)]
    [string]$InstallerSha256,

    [string]$OutputDir = "dist\winget\manifests\r\Rixcy\CleanSnap\$Version"
)

$ErrorActionPreference = "Stop"
$Version = $Version.TrimStart('v')
$installerUrl = "https://github.com/Rixcy/CleanSnap/releases/download/v$Version/CleanSnap-Setup-$Version.exe"

if ([string]::IsNullOrWhiteSpace($InstallerSha256)) {
    Write-Host "Fetching SHA256SUMS.txt from v$Version release..."
    $sumsUrl = "https://github.com/Rixcy/CleanSnap/releases/download/v$Version/SHA256SUMS.txt"
    $sums = (Invoke-WebRequest -Uri $sumsUrl -UseBasicParsing).Content -split "`n"
    $match = $sums | Where-Object { $_ -match "CleanSnap-Setup-$Version\.exe" } | Select-Object -First 1
    if (-not $match) {
        throw "Could not find CleanSnap-Setup-$Version.exe in SHA256SUMS.txt. Pass -InstallerSha256 explicitly."
    }
    $InstallerSha256 = ($match.Trim() -split '\s+')[0].ToUpperInvariant()
} else {
    $InstallerSha256 = $InstallerSha256.Trim().ToUpperInvariant()
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$releaseDate = (Get-Date).ToString("yyyy-MM-dd")

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.6.0.schema.json

PackageIdentifier: Rixcy.CleanSnap
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.6.0
"@ | Set-Content -Path (Join-Path $OutputDir "Rixcy.CleanSnap.yaml") -Encoding UTF8

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.6.0.schema.json

PackageIdentifier: Rixcy.CleanSnap
PackageVersion: $Version
InstallerType: inno
Scope: user
UpgradeBehavior: install
ReleaseDate: $releaseDate
Installers:
- Architecture: x64
  InstallerUrl: $installerUrl
  InstallerSha256: $InstallerSha256
ManifestType: installer
ManifestVersion: 1.6.0
"@ | Set-Content -Path (Join-Path $OutputDir "Rixcy.CleanSnap.installer.yaml") -Encoding UTF8

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.6.0.schema.json

PackageIdentifier: Rixcy.CleanSnap
PackageVersion: $Version
PackageLocale: en-US
Publisher: Rick Booth
PublisherUrl: https://github.com/Rixcy
PublisherSupportUrl: https://github.com/Rixcy/CleanSnap/issues
Author: Rick Booth
PackageName: CleanSnap
PackageUrl: https://github.com/Rixcy/CleanSnap
License: MIT
LicenseUrl: https://github.com/Rixcy/CleanSnap/blob/main/LICENSE
Copyright: Copyright (c) 2026 Rick Booth
ShortDescription: Fast, native CleanShot-style screenshot tool for Windows.
Description: >-
  CleanSnap is a lightweight native Windows screenshot utility inspired by CleanShot X.
  It features global Win+Shift+S region capture with crosshair guidelines and an 8x pixel
  magnifier loupe, a customizable corner Quick Access overlay with swipe-to-dismiss and
  drag-to-app file sharing, and always-on-top zoomable pinned floating windows.
Moniker: cleansnap
Tags:
- screenshot
- screen-capture
- cleanshot
- snipping
- pin
- productivity
- utility
ReleaseNotesUrl: https://github.com/Rixcy/CleanSnap/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: 1.6.0
"@ | Set-Content -Path (Join-Path $OutputDir "Rixcy.CleanSnap.locale.en-US.yaml") -Encoding UTF8

Write-Host "Generated winget manifests in: $OutputDir"
Get-ChildItem $OutputDir | Select-Object Name
