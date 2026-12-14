# Builds a release: a Release, self-contained build (no .NET or Windows App SDK install needed)
# with its installer, zipped and signed for in-app updates. Makes, ready to upload:
#   dist\upload\windows\ExLibris-Windows-<version>-x64.zip
#   dist\upload\windows\latest-x64.json      (what the app checks; signed)
# Upload the contents of dist\upload\ to https://lyfa.in/updates/exlibris/ (the zip first, then
# latest-x64.json, so the app never sees a version whose zip isn't there yet).
#
#   powershell -ExecutionPolicy Bypass -File Windows\build-release.ps1 -Notes "What's new"
# -Version overrides the version in ExLibris.App.csproj (for testing updates).
param(
    [string]$Notes = '',
    [string]$Version = ''
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$work = Join-Path $dist 'work'
$upload = Join-Path $dist 'upload\windows'

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$extra = @(); if ($Version) { $extra += "-p:Version=$Version" }
dotnet publish (Join-Path $root 'ExLibris.App') -c Release -r win-x64 --self-contained true -p:Platform=x64 @extra -o (Join-Path $work 'app')
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$version = (Get-Item (Join-Path $work 'app\ExLibris.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''
$folder = Join-Path $work "Ex Libris $version"
New-Item -ItemType Directory -Path $folder | Out-Null
Move-Item (Join-Path $work 'app') $folder
Copy-Item (Join-Path $root 'Installer\*') $folder

New-Item -ItemType Directory -Force -Path $upload | Out-Null
$zip = Join-Path $upload "ExLibris-Windows-$version-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $work -Recurse -Force

dotnet run --project (Join-Path $root 'Tools\ReleaseSigner') -c Release -- sign $zip windows-x64 $version (Join-Path $upload 'latest-x64.json') $Notes
if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
Write-Output "Made $zip ($([math]::Round((Get-Item $zip).Length / 1MB)) MB) and latest-x64.json"
