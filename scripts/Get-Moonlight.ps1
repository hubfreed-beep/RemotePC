[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.tools\moon'
$vendor = Join-Path $root 'vendor'
$dest = Join-Path $vendor 'Moonlight'
$version = '6.2.0'
$release = "https://github.com/moonlight-stream/moonlight-qt/releases/download/v$version"
$archiveName = "MoonlightPortable-x64-$version.zip"
$sourceName = "MoonlightSrc-$version.tar.gz"

# Digests from https://github.com/moonlight-stream/moonlight-qt/releases/expanded_assets/v6.2.0
$archiveHash = '6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf'
$sourceHash = '217afac54e4f8734f3d97b32cb8c8b46b677e87f25b77c945343dd06f359e189'
$licenseHash = '589ed823e9a84c56feb95ac58e7cf384626b9cbf4fda2a907bc36e103de1bad2'

function Get-VerifiedMoonlightFile([string] $Url, [string] $FileName, [string] $Digest) {
    $file = Join-Path $cache $FileName
    if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Digest) {
        curl.exe --fail --location --silent --show-error --retry 3 --proto '=https' --output $file $Url
        if ($LASTEXITCODE -ne 0) { throw "Could not download $Url" }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Digest) {
            throw "SHA256 verification failed for $FileName."
        }
    }
    return $file
}

if (Test-Path -LiteralPath $dest) {
    if ((Test-Path -LiteralPath "$dest\Moonlight.exe") -and
        (Test-Path -LiteralPath "$dest\$sourceName") -and
        (Test-Path -LiteralPath "$dest\NOTICE.txt")) {
        Write-Host "Moonlight $version already present in $dest"
        return
    }
    throw "Refusing to merge with an incomplete or older Moonlight directory. Back it up and move it aside before retrying: $dest"
}

New-Item -ItemType Directory -Force -Path $cache, $vendor | Out-Null
$archive = Get-VerifiedMoonlightFile "$release/$archiveName" $archiveName $archiveHash
$source = Get-VerifiedMoonlightFile "$release/$sourceName" $sourceName $sourceHash
$license = Get-VerifiedMoonlightFile "https://raw.githubusercontent.com/moonlight-stream/moonlight-qt/v$version/LICENSE" 'LICENSE.txt' $licenseHash
$staging = Join-Path $cache ([guid]::NewGuid().ToString())
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::ExtractToDirectory($archive, $staging)
if (!(Test-Path -LiteralPath "$staging\Moonlight.exe")) { throw 'Moonlight.exe is missing.' }
Copy-Item -LiteralPath $source,$license -Destination $staging
@"
Moonlight PC $version for Windows x64 | Moonlight Game Streaming Project
https://moonlight-stream.org/

This directory contains the unmodified upstream portable distribution.
Moonlight is a separate application launched via its command-line interface.
Moonlight license: GNU General Public License version 3 (LICENSE.txt).
The upstream source archive is included as $sourceName.

Upstream release: https://github.com/moonlight-stream/moonlight-qt/releases/tag/v$version
Portable distribution: $release/$archiveName
SHA256: $archiveHash
Source distribution: $release/$sourceName
SHA256: $sourceHash

Bundled libraries remain under their respective licenses.
See Moonlight's About page and the upstream project for additional credits.
"@ | Set-Content -LiteralPath "$staging\NOTICE.txt" -Encoding ASCII
Move-Item -LiteralPath $staging -Destination $dest
Write-Host "Verified and unpacked Moonlight $version in $dest"
