# Builds a release: a Release, self-contained build (no .NET or Windows App SDK install needed),
# packed into an installer and signed for in-app updates. Makes, ready to upload:
#   dist\upload\windows\ExLibris-Setup-<version>-x64.exe
#   dist\upload\windows\setup-x64.json        (what the app checks; signed)
# With -LegacyZip, also the zip that copies installed from the 0.2.0 zip update with:
#   dist\upload\windows\ExLibris-Windows-<version>-x64.zip
#   dist\upload\windows\latest-x64.json
# Upload the contents of dist\upload\ to https://lyfa.in/updates/exlibris/: the .exe and .zip
# first, the .json files last, so the app never sees a version whose file isn't there yet.
#
#   powershell -ExecutionPolicy Bypass -File Windows\build-release.ps1 -Notes "What's new"
# -Version overrides the version in ExLibris.App.csproj (for testing updates).
# Needs Inno Setup 6 (winget install JRSoftware.InnoSetup).
param(
    [string]$Notes = '',
    [string]$Version = '',
    [switch]$LegacyZip
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$work = Join-Path $dist 'work'
$upload = Join-Path $dist 'upload\windows'

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is needed: winget install JRSoftware.InnoSetup' }

function Write-Signed([string]$file, [string]$manifest) {
    dotnet run --project (Join-Path $root 'Tools\ReleaseSigner') -c Release -- sign $file windows-x64 $script:version $manifest $Notes
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
}

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$extra = @(); if ($Version) { $extra += "-p:Version=$Version" }
$app = Join-Path $work 'app'
dotnet publish (Join-Path $root 'ExLibris.App') -c Release -r win-x64 --self-contained true -p:Platform=x64 @extra -o $app
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$script:version = (Get-Item (Join-Path $app 'ExLibris.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''
New-Item -ItemType Directory -Force -Path $upload | Out-Null

# The installer
& $iscc /Q "/DAppVersion=$version" "/DSourceDir=$app" "/DOutputDir=$upload" (Join-Path $root 'Installer\ExLibris.iss')
if ($LASTEXITCODE -ne 0) { throw 'Making the installer failed.' }
$setup = Join-Path $upload "ExLibris-Setup-$version-x64.exe"
Write-Signed $setup (Join-Path $upload 'setup-x64.json')
Write-Output "Made $setup ($([math]::Round((Get-Item $setup).Length / 1MB)) MB) and setup-x64.json"

# The zip, for copies installed from the 0.2.0 zip (they read latest-x64.json)
if ($LegacyZip) {
    $folder = Join-Path $work "Ex Libris $version"
    New-Item -ItemType Directory -Path $folder | Out-Null
    Copy-Item $app $folder -Recurse
    Copy-Item (Join-Path $root 'Installer\*') $folder -Exclude '*.iss'
    $zip = Join-Path $upload "ExLibris-Windows-$version-x64.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
    Write-Signed $zip (Join-Path $upload 'latest-x64.json')
    Write-Output "Made $zip and latest-x64.json"
}
Remove-Item $work -Recurse -Force
