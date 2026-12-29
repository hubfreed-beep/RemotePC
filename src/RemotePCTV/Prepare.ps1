# PowerShell 7. Build an isolated, complete Android Studio project from pinned upstream sources.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$Cache = "$PSScriptRoot\..\..\.tools\android",
    [string]$OfficialApk = "$PSScriptRoot\..\..\dist\TV\Moonlight-12.2-Android-TV.apk"
)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Destination) { throw 'Choose a new, empty staging path.' }
[void](New-Item -ItemType Directory -Path $Cache -Force)
$Cache = (Resolve-Path -LiteralPath $Cache).Path
$Destination = [io.path]::GetFullPath($Destination, (Get-Location).Path)
function Get-VerifiedArchive([string]$Uri, [string]$File, [string]$Digest) {
    if (!(Test-Path -LiteralPath $File)) {
        [void](New-Item -ItemType Directory -Path (Split-Path $File) -Force)
        Invoke-WebRequest -Uri $Uri -OutFile $File
    }
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Digest) {
        throw "Unexpected SHA-256 for $File"
    }
}
function Expand-Source([string]$ZipPath,[string]$Target) {
    [void](New-Item -ItemType Directory -Path $Target -Force)
    $safe = [IO.Path]::GetFullPath($Target) + [IO.Path]::DirectorySeparatorChar
    $zip = [IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        foreach ($entry in $zip.Entries) {
            if (!$entry.Name) { continue }
            $suffix = $entry.FullName -replace '^[^/]+/',''
            $to = [IO.Path]::GetFullPath([IO.Path]::Combine($safe,$suffix))
            if (!$to.StartsWith($safe,[StringComparison]::OrdinalIgnoreCase)) { throw "Invalid archive entry" }
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$to,$false)
        }
    } finally { $zip.Dispose() }
}
Get-VerifiedArchive 'https://codeload.github.com/moonlight-stream/moonlight-android/zip/refs/tags/v12.2' "$Cache\source.zip" 'deecec113ec149f13c823022f89807b18495f30b141851d66fe8d3dc9a348d4f'
Get-VerifiedArchive 'https://github.com/moonlight-stream/moonlight-android/releases/download/v12.2/app-nonRoot-release.apk' $OfficialApk 'a871f6190365386ef3ac5722a016d4da015ee1555631ec257f6e5dc3f4a45fe0'
Expand-Source "$Cache\source.zip" $Destination
$nativeRoot = "$Destination\app\src\main\jni\moonlight-core"
$record = Get-Content -LiteralPath "$PSScriptRoot\native-sources.txt" -Raw
$matchesNative = [regex]::Matches($record,'(?m)^Path: ([^ \r\n]+)/\r?\nCommit: ([0-9a-f]{40})\r?\nSource: (https://codeload\.github\.com/\S+)\r?\nArchive SHA256: ([0-9a-f]{64})')
if ($matchesNative.Count -ne 3) { throw 'Expected three pinned native repositories.' }
foreach ($m in $matchesNative) {
    $folder = $m.Groups[1].Value
    if ($folder -notin @('moonlight-common-c','moonlight-common-c/enet','moonlight-common-c/nanors')) { throw $folder }
    $file = "$Cache\native-source\$($m.Groups[2].Value).zip"
    Get-VerifiedArchive $m.Groups[3].Value $file $m.Groups[4].Value
    Expand-Source $file "$nativeRoot\$folder"
}
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $OfficialApk).Path)
try {
    foreach ($abi in 'arm64-v8a','armeabi-v7a','x86','x86_64') {
        $lib=$zip.GetEntry("lib/$abi/libmoonlight-core.so")
        if (!$lib) { throw "Missing native library for $abi" }
        $folder=New-Item -ItemType Directory -Path "$Destination\app\src\main\jniLibs\$abi" -Force
        [IO.Compression.ZipFileExtensions]::ExtractToFile($lib,"$folder\libmoonlight-core.so",$false)
    }
} finally { $zip.Dispose() }

Copy-Item "$PSScriptRoot\app\*" "$Destination\app" -Recurse -Force
$game="$Destination\app\src\main\java\com\limelight\Game.java"
$before='performanceOverlayView.setText(text);'
$after='performanceOverlayView.setText(text + com.limelight.tv.TvHomeActivity.liveMode(getWindowManager().getDefaultDisplay()));'
$body=[IO.File]::ReadAllText($game)
if (!$body.Contains($before)) { throw 'Unexpected Game.java' }
[IO.File]::WriteAllText($game,$body.Replace($before,$after))
# Reuse Moonlight's own GL initialization, app picker and PIN pairing flow.
$pcView="$Destination\app\src\main\java\com\limelight\PcView.java"
$body=[IO.File]::ReadAllText($pcView).Replace([Environment]::NewLine, [string][char]10)
# The existing picker is private to this APK. Consume one host selection on
# foreground updates, never on an arbitrary mDNS result or a restored activity.
$hooks = [ordered]@{
    'private RelativeLayout noPcFoundLayout;' = @'
    private com.limelight.tv.TvHostRequest.Pending tvRequest;
    private String tvDirect;
    private void openRequestedHost(ComputerDetails details) {
        if (tvRequest == null || !inForeground || isFinishing() || isDestroyed()) return;
        switch (tvRequest.take(details)) {
            case PAIR: tvDirect = details.uuid; doPair(details); break;
            case APPS: tvDirect = details.uuid; doAppList(details, false, false); break;
            default: break;
        }
    }
'@
    'super.onCreate(savedInstanceState);' = '        if (savedInstanceState == null) tvRequest = new com.limelight.tv.TvHostRequest.Pending(getIntent());'
    'updateComputer(details);' = '                                openRequestedHost(details);'
    'protected void onPause() {' = '        tvRequest = null;'
    'public void onCreateContextMenu(ContextMenu menu, View v, ContextMenuInfo menuInfo) {' = '        tvRequest = null;'
    'ComputerObject computer = (ComputerObject) pcGridAdapter.getItem(pos);' = '                tvRequest = null;'
    ('i.putExtra(AppView.SHOW_HIDDEN_APPS_EXTRA, showHiddenGames);' + [char]10 + '        startActivity(i);') = '        if (tvDirect != null && tvDirect.equals(computer.uuid)) finish();'
}
foreach ($key in $hooks.Keys) {
    if (!$body.Contains($key) -or $body.IndexOf($key) -ne $body.LastIndexOf($key)) { throw "Unexpected PcView source near $key" }
    $body=$body.Replace($key, $key + [Environment]::NewLine + $hooks[$key])
}
[IO.File]::WriteAllText($pcView,$body)
Add-Content "$Destination\gradle\wrapper\gradle-wrapper.properties" -Value 'distributionSha256Sum=acd53f1edaf02f1a8ff99879f8a34b302661a057d9b063ae9e35b552f804d20a'
Copy-Item "$PSScriptRoot\native-sources.txt","$PSScriptRoot\Make-Art.ps1","$PSScriptRoot\BUILD-TV.md" $Destination
[void](New-Item -ItemType Directory -Path "$Destination\app\src\main\assets" -Force)
Copy-Item "$Destination\LICENSE.txt" "$Destination\app\src\main\assets\Moonlight-GPL-3.0.txt"
Write-Host "Android Studio project prepared at $Destination"
