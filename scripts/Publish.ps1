[CmdletBinding()]
param([switch]$Versioned)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $root '.tools\dotnet\dotnet.exe'
if (!(Test-Path $dotnet)) { $dotnet = (Get-Command dotnet.exe).Source }
$dist = Join-Path $root 'dist'
$destination = Join-Path $dist 'RemotePC'
$project = Join-Path $root 'src\RemotePC\RemotePC.csproj'
$version=([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
if($Versioned){ $destination=Join-Path $dist "RemotePC-$version" }
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
& "$PSScriptRoot\Get-Moonlight.ps1"
& "$PSScriptRoot\Get-Sunshine.ps1"
New-Item -ItemType Directory -Path $destination -Force | Out-Null
& $dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $destination
if ($LASTEXITCODE -ne 0) { throw 'Failed to publish RemotePC' }

# Only package expected files from the verified upstream archives and clean build.
# Exclude per-user settings and any logs that a previous run might have written.
$staging = Join-Path "$root\.tools" ([guid]::NewGuid().ToString())
$stageApp = Join-Path $staging 'RemotePC'
New-Item -ItemType Directory -Force -Path "$stageApp\licenses" | Out-Null
Copy-Item -LiteralPath "$destination\RemotePC.exe" -Destination $stageApp
'@start "" "%~dp0RemotePC.exe" --client' | Set-Content "$stageApp\启动控制端.cmd" -Encoding ascii
Copy-Item -LiteralPath "$root\vendor\Moonlight","$root\vendor\Sunshine","$root\docs" -Destination $stageApp -Recurse
Copy-Item -LiteralPath "$root\README.md" -Destination $stageApp
Get-Content "$root\docs\快速开始.txt" -Raw | Set-Content "$stageApp\快速开始.txt" -Encoding utf8BOM
$assets = Get-Content "$root\src\RemotePC\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$directory = $assets.packageFolders.Keys | Select-Object -First 1
$packages = @($assets.project.frameworks.Values.downloadDependencies | ForEach-Object {
    $_.name.ToLowerInvariant() + '/' + $_.version.TrimStart('[').Split(',')[0].TrimEnd(']')
})
$packages += @($assets.libraries.Values | Where-Object { $_.type -eq 'package' } | ForEach-Object { $_.path })
foreach ($package in ($packages | Select-Object -Unique)) {
    $dir = Join-Path $directory $package
    if (Test-Path $dir) {
        foreach ($license in (Get-ChildItem $dir -File | Where-Object { $_.Name -match '^(license|third-party-notices)(\.txt)?$' })) {
            $prefix = $package.Replace('/','-')
            Copy-Item -LiteralPath $license.FullName -Destination "$stageApp\licenses\$prefix-$($license.Name)"
        }
    }
}
if (!(Test-Path "$stageApp\licenses\*netcore.app.runtime*LICENSE*")) {throw 'Missing runtime license.'}
Get-ChildItem -LiteralPath $stageApp | Where-Object Name -ne 'RemotePC.exe' | Copy-Item -Destination $destination -Recurse -Force
$archive = Join-Path $dist 'RemotePC-win-x64.zip'
if($Versioned){ $archive=Join-Path $dist "RemotePC-$version-Windows-x64.zip" }
$temporary = Join-Path $staging 'RemotePC-win-x64.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($stageApp,$temporary,[IO.Compression.CompressionLevel]::Fastest,$true,[Text.Encoding]::UTF8)
Copy-Item -LiteralPath $temporary -Destination $archive -Force
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $([IO.Path]::GetFileName($archive))" | Set-Content -LiteralPath "$archive.sha256" -Encoding ascii
Write-Host "Created $archive  SHA256 $hash"
