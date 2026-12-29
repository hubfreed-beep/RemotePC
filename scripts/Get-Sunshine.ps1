[CmdletBinding()]
param()

# Download and verify only. This script never runs the installer or touches an installed host.
$ErrorActionPreference = 'Stop'
$version = '2026.914.233613'
$commit = '63d35f702ee9e362e43263742981836ec0710384'
$project = 'https://github.com/SunshineStream/Sunshine'
$dest = Join-Path (Split-Path -Parent $PSScriptRoot) 'vendor\Sunshine'
$msi = 'Sunshine-Windows-AMD64-installer.msi'
$source = "Sunshine-$version.tar.gz"
$msiUrl = "$project/releases/download/v$version/$msi"
$sourceUrl = "$project/archive/refs/tags/v$version.tar.gz"
$licenseUrl = "https://raw.githubusercontent.com/SunshineStream/Sunshine/v$version/LICENSE"

# MSI digest published at https://github.com/SunshineStream/Sunshine/releases/expanded_assets/v2026.914.233613
# GitHub's tag archive contains the release commit ID in its global PAX header.
# The standalone license matches the LICENSE file inside that archive byte for byte.
$msiDigest = '1d7fed8beecd5889dc7ff14cf9f42d6d38f37c3066c13c6c2a5f4e91847e0ccf'
$sourceDigest = '8daf9d5d77b04e501132a0a5529d40f36431a5925f4a3ba2fb30d5984f31eebd'
$licenseDigest = '3972dc9744f6499f0f9b2dbf76696f2ae7ad8af9b23dde66d6af86c9dfb36986'

function Get-VerifiedSunshineFile([string] $Url, [string] $Name, [string] $ExpectedHash) {
    $file = Join-Path $dest $Name
    if (Test-Path -LiteralPath $file) {
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $ExpectedHash) {
            throw "Existing file differs from the expected upstream file. Inspect it before retrying: $file"
        }
        return
    }
    $temp = Join-Path $dest ([System.IO.Path]::GetRandomFileName())
    try {
        curl.exe --fail --location --silent --show-error --retry 3 --proto '=https' --output $temp $Url
        if ($LASTEXITCODE -ne 0) { throw "Could not download $Url" }
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $ExpectedHash) {
            throw "SHA256 mismatch for $Name"
        }
        Move-Item -LiteralPath $temp -Destination $file
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}

New-Item -ItemType Directory -Path $dest -Force | Out-Null
Get-VerifiedSunshineFile $msiUrl $msi $msiDigest
Get-VerifiedSunshineFile $sourceUrl $source $sourceDigest
Get-VerifiedSunshineFile $licenseUrl 'LICENSE.txt' $licenseDigest
$signature = Get-AuthenticodeSignature -LiteralPath (Join-Path $dest $msi)
if ($signature.Status -ne 'Valid') {
    throw "Windows could not validate the MSI signature. $($signature.StatusMessage)"
}

@"
Sunshine $version for Windows x64 | LizardByte and Sunshine contributors
Sunshine runs separately as a Windows streaming host. Installation on the host is optional.
The unmodified installer, the upstream release tag source archive and the GNU General
Public License v3 text (LICENSE.txt) are included in this directory.

Release page: $project/releases/tag/v$version
Commit: $commit
Installer: $msiUrl
SHA256: $msiDigest
Source: $sourceUrl
SHA256: $sourceDigest
License: $licenseUrl
SHA256: $licenseDigest

GitHub tag archives omit the contents of Git submodules. For the source tree including
the upstream dependency revisions, use Git with the pinned release tag:
  git clone --recurse-submodules --branch v$version --depth 1 $project.git
  git -C Sunshine rev-parse HEAD
The last command should print $commit.
Build documentation: $project/tree/v$version/docs
Third-party components retain their respective licenses.
"@ | Set-Content -LiteralPath (Join-Path $dest 'NOTICE.txt') -Encoding ASCII

Write-Host "Verified Sunshine $version and source archive in $dest. No installation performed."
