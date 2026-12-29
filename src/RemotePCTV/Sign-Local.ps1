# PowerShell 7 / Windows. Keep the private keystore OUT of distribution archives.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Unsigned,
    [Parameter(Mandatory)][string]$Output,
    [string]$Root="$PSScriptRoot\..\..\.tools\android"
)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'This helper uses the Windows user profile to protect the signing password.' }
$Root=(Resolve-Path -LiteralPath $Root).Path
$Unsigned=(Resolve-Path -LiteralPath $Unsigned).Path
if (Test-Path -LiteralPath $Output) { throw 'Choose a new output name.' }
$Output=[IO.Path]::GetFullPath($Output,(Get-Location).Path)
$keys="$Root\keys"
[void][IO.Directory]::CreateDirectory($keys)
$key="$keys\remotepctv.p12"
$secret="$keys\signing.dpapi"
$env:JAVA_HOME="$Root\jdk"
$tools="$Root\sdk\build-tools\37.0.0"
try {
    if (!(Test-Path -LiteralPath $secret)) {
        if (Test-Path -LiteralPath $key) { throw 'The existing signing key needs its original saved password.' }
        $bytes=[Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
        $random=[Convert]::ToHexString($bytes)
        ConvertTo-SecureString $random -AsPlainText -Force | ConvertFrom-SecureString | Set-Content $secret
        $random=$null
    }
    $protected=Get-Content -LiteralPath $secret | ConvertTo-SecureString
    $env:RPC_SIGN_PASS=([PSCredential]::new('sign',$protected)).GetNetworkCredential().Password
    if (!(Test-Path -LiteralPath $key)) {
        & "$env:JAVA_HOME\bin\keytool.exe" -genkeypair -alias remotepctv -storepass:env RPC_SIGN_PASS -keypass:env RPC_SIGN_PASS -keystore "$key" -storetype PKCS12 -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=RemotePC TV Local Build'
        if ($LASTEXITCODE) { throw 'Failed to generate signing key' }
    }
    & "$tools\apksigner.bat" sign --ks "$key" --ks-pass env:RPC_SIGN_PASS --ks-key-alias remotepctv --v4-signing-enabled false --out "$Output" "$Unsigned"
    if ($LASTEXITCODE) { throw 'Android signing failed' }
    & "$tools\apksigner.bat" verify --verbose --print-certs "$Output"
    if ($LASTEXITCODE) { throw 'Verification failed' }
    & "$tools\zipalign.exe" -c -P 16 4 "$Output"
    if ($LASTEXITCODE) { throw 'Alignment check failed' }
} finally {
    $env:RPC_SIGN_PASS=$null
}
