# Usage: build-release.ps1 [-Version x.y.z] [-LegacyZip]
# The version needs an entry in site\exlibris\changelog\windows.json first.
# With EXLIBRIS_UPDATES_HOST set it also publishes (publish-release.ps1). Otherwise upload the .exe (and .zip) before the .json files.
param(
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

$planned = if ($Version) { $Version } else { ([xml](Get-Content (Join-Path $root 'ExLibris.App\ExLibris.App.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
$changelog = Join-Path (Split-Path $root) 'site\exlibris\changelog\windows.json'
$entry = (Get-Content $changelog -Raw -Encoding UTF8 | ConvertFrom-Json) | Where-Object { $_.version -eq $planned }
if (-not $entry -or -not $entry.changes) { throw "Add version $planned to site\exlibris\changelog\windows.json first." }

function Write-Signed([string]$file, [string]$manifest) {
    dotnet run --project (Join-Path $root 'Tools\ReleaseSigner') -c Release -- sign $file windows-x64 $script:version $manifest
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
}

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$extra = @(); if ($Version) { $extra += "-p:Version=$Version" }
$app = Join-Path $work 'app'
dotnet publish (Join-Path $root 'ExLibris.App') -c Release -r win-x64 --self-contained true -p:Platform=x64 @extra -o $app
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$script:version = (Get-Item (Join-Path $app 'ExLibris.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''
New-Item -ItemType Directory -Force -Path $upload | Out-Null

& $iscc /Q "/DAppVersion=$version" "/DSourceDir=$app" "/DOutputDir=$upload" (Join-Path $root 'Installer\ExLibris.iss')
if ($LASTEXITCODE -ne 0) { throw 'Making the installer failed.' }
$setup = Join-Path $upload "ExLibris-Setup-$version-x64.exe"
Write-Signed $setup (Join-Path $upload 'setup-x64.json')
Write-Output "Made $setup ($([math]::Round((Get-Item $setup).Length / 1MB)) MB) and setup-x64.json"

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

if ($env:EXLIBRIS_UPDATES_HOST) { & (Join-Path $root 'publish-release.ps1') -Version $version }
else { Write-Output 'Not published: set EXLIBRIS_UPDATES_HOST, or run publish-release.ps1 later.' }
