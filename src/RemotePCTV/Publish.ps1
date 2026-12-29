#Requires -Version 7.0
# From PowerShell 7 on the original Windows signing account:
#   pwsh -NoProfile -File .\src\RemotePCTV\Publish.ps1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'The signing key is protected by Windows DPAPI.' }
$repo = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
$cache = "$repo\.tools\android"
$dist = "$repo\dist\TV"
$tools = "$cache\sdk\build-tools\37.0.0"
$pwsh = "$PSHOME\pwsh.exe"
$gradle = "$cache\gradle\bin\gradle.bat"
$official = "$dist\Moonlight-12.2-Android-TV.apk"
$baseline = "$dist\RemotePC-TV-1.0.0.apk"
$guide = "$repo\docs\电视版快速开始.txt"
$keyFile = "$cache\keys\remotepctv.p12"
$passwordFile = "$cache\keys\signing.dpapi"

function Assert-ReleaseInput([string]$Path) {
    if (![IO.File]::Exists($Path) -or (Get-Item -LiteralPath $Path).Length -eq 0) {
        throw "Missing or empty required file: $Path"
    }
}

function Get-ApkCertificateDigest([string]$Apk) {
    $report = & "$tools\apksigner.bat" verify --print-certs $Apk
    if ($LASTEXITCODE -ne 0) { throw "APK signature verification failed: $Apk" }
    $certs = [regex]::Matches(($report -join "`n"), '(?im)^(?:V[\d.]+ Signer:|Signer #\d+) certificate SHA-256 digest:\s*([a-f0-9]{64})\s*$')
    if ($certs.Count -ne 1) { throw "Expected one signing certificate: $Apk" }
    return $certs[0].Groups[1].Value.ToLowerInvariant()
}

function Get-TvVersionCode([string]$Apk, [string]$ExpectedVersion) {
    $badging = & "$tools\aapt2.exe" dump badging $Apk
    if ($LASTEXITCODE -ne 0) { throw "aapt2 dump badging failed: $Apk" }
    $package = $badging -match '^package: ' | Select-Object -First 1
    $code = [regex]::Match([string]$package, "versionCode='(\d+)'")
    if (!$package -or !$package.Contains("name='io.remotepc.livingroom'") -or
        !$package.Contains("versionName='$ExpectedVersion'") -or !$code.Success) {
        throw "Unexpected Android package or version: $Apk"
    }
    $tree = & "$tools\aapt2.exe" dump xmltree $Apk --file AndroidManifest.xml
    if ($LASTEXITCODE -ne 0) { throw "aapt2 dump xmltree failed: $Apk" }
    $activities = ($tree -join "`n") -split '(?m)^[ \t]*E:\s+activity(?:-alias)?\s'
    $launcher = @($activities | Where-Object {
        $_.Contains('com.limelight.tv.TvHomeActivity') -and
        $_.Contains('android.intent.action.MAIN') -and
        $_.Contains('android.intent.category.LEANBACK_LAUNCHER')
    })
    if ($launcher.Count -ne 1) { throw "TV launcher activity is missing or ambiguous: $Apk" }
    return [long]$code.Groups[1].Value
}

function Assert-TvTestResults([string]$Project, [string]$Screenshot) {
    $results = "$Project\app\build\test-results\testNonRootDebugUnitTest"
    $reports = @(Get-ChildItem -LiteralPath $results -File -Filter 'TEST-*.xml')
    $passed = 0
    foreach ($report in $reports) {
        [xml]$xml = Get-Content -LiteralPath $report.FullName -Raw -Encoding utf8
        $suite = $xml.testsuite
        if (!$suite -or [int]$suite.failures -ne 0 -or [int]$suite.errors -ne 0 -or
            [int]$suite.skipped -ne 0 -or [int]$suite.tests -ne $suite.SelectNodes('testcase').Count) {
            throw "Invalid, skipped or failed test suite: $($report.Name)"
        }
        if ($suite.name -like 'com.limelight.tv.*') { $passed += [int]$suite.tests }
    }
    if ($passed -lt 1) { throw 'No RemotePC TV tests ran.' }
    Assert-ReleaseInput $Screenshot
    $png = [IO.File]::ReadAllBytes($Screenshot)
    if ($png.Length -lt 24 -or [BitConverter]::ToString($png, 0, 8) -ne '89-50-4E-47-0D-0A-1A-0A') {
        throw 'The TV home test did not produce a valid PNG header.'
    }
    Write-Host "Passed $passed RemotePC TV tests. Reports: $results"
}

function Write-ReleaseChecksums([string]$Path, [string[]]$Files) {
    $lines = foreach ($file in $Files) {
        $digest = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        "$digest  $([IO.Path]::GetFileName($file))"
    }
    $lines | Out-File -LiteralPath $Path -Encoding utf8NoBOM -NoClobber
}

$build = Get-Content -LiteralPath "$PSScriptRoot\app\build.gradle" -Raw
$versions = [regex]::Matches($build, '(?m)^\s*versionName\s*(?:=\s*)?[''"](\d+\.\d+\.\d+)[''"]\s*$')
if ($versions.Count -ne 1) { throw 'Expected one numeric versionName in app/build.gradle.' }
$version = $versions[0].Groups[1].Value
$prefix = "RemotePC-TV-$version"
$names = @("$prefix.apk", "$prefix-source.zip", "$prefix-Share.zip", "$prefix-Home.png", "$prefix-SHA256SUMS.txt")
foreach ($name in $names) {
    if (Test-Path -LiteralPath "$dist\$name") { throw "Refusing to overwrite $dist\$name" }
}

# Prepare.ps1 can fetch missing inputs. Require the complete local cache before calling it.
foreach ($file in @($pwsh, $gradle, "$cache\jdk\bin\java.exe", "$tools\aapt2.exe", "$tools\apksigner.bat",
        "$tools\zipalign.exe", $baseline, $guide, $keyFile, $passwordFile, $official, "$cache\source.zip")) {
    Assert-ReleaseInput $file
}
$native = Get-Content -LiteralPath "$PSScriptRoot\native-sources.txt" -Raw
$commits = [regex]::Matches($native, '(?m)^Commit: ([0-9a-f]{40})\r?$')
if ($commits.Count -ne 3) { throw 'Expected three pinned native dependencies.' }
foreach ($commit in $commits) {
    Assert-ReleaseInput "$cache\native-source\$($commit.Groups[1].Value).zip"
}

# Everything except the five verified distribution files stays in a new short staging directory.
$stage = Join-Path $cache ('t' + [guid]::NewGuid().ToString('N').Substring(0, 7))
if ($stage -match '\s') { throw 'Use a workspace path without spaces for this Android build.' }
$project = "$stage\p"
$share = "$stage\share"
$apk = "$share\$prefix.apk"
$sourceZip = "$share\$prefix-source.zip"
$shareZip = "$stage\$prefix-Share.zip"
$homePng = "$stage\$prefix-Home.png"
$sums = "$stage\$prefix-SHA256SUMS.txt"
[void](New-Item -ItemType Directory -Path $stage)
[void](New-Item -ItemType Directory -Path $share)
Write-Host "Staging $prefix in $stage"

$environment = @{
    JAVA_HOME = "$cache\jdk"
    ANDROID_HOME = "$cache\sdk"
    ANDROID_SDK_ROOT = "$cache\sdk"
    GRADLE_USER_HOME = "$cache\gradle-home"
    RPC_TV_TEST_SCREENSHOT = "$stage\home.png"
}
$previous = @{}
try {
    foreach ($item in $environment.GetEnumerator()) {
        $previous[$item.Key] = [Environment]::GetEnvironmentVariable($item.Key)
        [Environment]::SetEnvironmentVariable($item.Key, $item.Value)
    }
    $originalSigner = Get-ApkCertificateDigest $baseline
    $oldCode = Get-TvVersionCode $baseline '1.0.0'
    & $pwsh -NoProfile -NonInteractive -File "$PSScriptRoot\Prepare.ps1" -Destination $project -Cache $cache -OfficialApk $official
    if ($LASTEXITCODE -ne 0) { throw 'Preparing the local project failed.' }

    # Zip the complete prepared sources before Gradle creates caches, metadata or reports.
    $unexpected = Get-ChildItem -LiteralPath $project -Recurse -Force | Where-Object {
        $_.Name -match '^(?:\.gradle|local\.properties)$|\.(?:apk|p12|jks|keystore|dpapi)$' -or
        ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    } | Select-Object -First 1
    if ($unexpected) { throw "Unexpected source archive entry: $($unexpected.FullName)" }
    [IO.Compression.ZipFile]::CreateFromDirectory($project, $sourceZip)
    Copy-Item -LiteralPath "$project\LICENSE.txt", $guide -Destination $share

    Push-Location -LiteralPath $project
    try {
        & $gradle --offline --no-daemon --no-build-cache --console=plain ':app:assembleNonRootRelease' ':app:testNonRootDebugUnitTest'
        if ($LASTEXITCODE -ne 0) { throw 'Android release build or tests failed.' }
    } finally { Pop-Location }
    Assert-TvTestResults $project $env:RPC_TV_TEST_SCREENSHOT
    Copy-Item -LiteralPath $env:RPC_TV_TEST_SCREENSHOT -Destination $homePng
    $unsigned = "$project\app\build\outputs\apk\nonRoot\release\app-nonRoot-release-unsigned.apk"
    Assert-ReleaseInput $unsigned

    # Sign-Local supports first-time setup. Here both originals must already exist and
    # remain open for reading until signing finishes, so a replacement key can't be created.
    $keyLock = [IO.File]::OpenRead($keyFile)
    try {
        $passwordLock = [IO.File]::OpenRead($passwordFile)
        try {
            & $pwsh -NoProfile -NonInteractive -File "$PSScriptRoot\Sign-Local.ps1" -Unsigned $unsigned -Output $apk -Root $cache
            if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
        } finally { $passwordLock.Dispose() }
    } finally { $keyLock.Dispose() }
    if ((Get-ApkCertificateDigest $apk) -ne $originalSigner) { throw 'Signing certificate differs from 1.0.0.' }
    if ((Get-TvVersionCode $apk $version) -le $oldCode) { throw 'versionCode must increase for an upgrade.' }

    $contents = @($apk, $sourceZip, "$share\LICENSE.txt", "$share\电视版快速开始.txt")
    Write-ReleaseChecksums "$share\SHA256SUMS.txt" $contents
    [IO.Compression.ZipFile]::CreateFromDirectory($share, $shareZip)
    $outputs = @($apk, $sourceZip, $shareZip, $homePng)
    Write-ReleaseChecksums $sums $outputs
    foreach ($file in ($outputs + $sums)) {
        $destination = Join-Path $dist ([IO.Path]::GetFileName($file))
        [IO.File]::Copy($file, $destination, $false)
        Write-Host $destination
    }
} finally {
    foreach ($item in $previous.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($item.Key, $item.Value)
    }
}
