# Builds the installable zip: dist\ExLibris-Windows-<version>-x64.zip, holding the app
# (Release, self-contained: no .NET or Windows App SDK install needed) and the installer.
# Run from anywhere: powershell -ExecutionPolicy Bypass -File Windows\build-release.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$work = Join-Path $dist 'work'

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
dotnet publish (Join-Path $root 'ExLibris.App') -c Release -r win-x64 --self-contained true -p:Platform=x64 -o (Join-Path $work 'app')
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$version = (Get-Item (Join-Path $work 'app\ExLibris.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''
$name = "Ex Libris $version"
$folder = Join-Path $work $name
New-Item -ItemType Directory -Path $folder | Out-Null
Move-Item (Join-Path $work 'app') $folder
Copy-Item (Join-Path $root 'Installer\*') $folder

$zip = Join-Path $dist "ExLibris-Windows-$version-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $work -Recurse -Force
Write-Output "Made $zip ($([math]::Round((Get-Item $zip).Length / 1MB)) MB)"
