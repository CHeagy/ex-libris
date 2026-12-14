# Usage: publish-release.ps1 [-Version x.y.z]
# Needs EXLIBRIS_UPDATES_HOST (the server's ssh address, e.g. you@lyfa.in). Optional: EXLIBRIS_UPDATES_DIR.
param([string]$Version = '')
$ErrorActionPreference = 'Stop'
$upload = Join-Path $PSScriptRoot 'dist\upload\windows'
$server = $env:EXLIBRIS_UPDATES_HOST
if (-not $server) { throw "Set EXLIBRIS_UPDATES_HOST to the server's ssh address, e.g. you@lyfa.in" }
$base = if ($env:EXLIBRIS_UPDATES_DIR) { $env:EXLIBRIS_UPDATES_DIR } else { '/var/www/lyfa.in/updates/exlibris' }
$remote = "$base/windows"
$feed = 'https://lyfa.in/updates/exlibris/windows'

$setupJson = Join-Path $upload 'setup-x64.json'
if (-not (Test-Path $setupJson)) { throw "Nothing to publish in $upload; run build-release.ps1 first." }
if (-not $Version) { $Version = (Get-Content $setupJson -Raw | ConvertFrom-Json).version }

$staging = Join-Path ([IO.Path]::GetTempPath()) "exlibris-publish-$PID"
New-Item -ItemType Directory -Force -Path $staging | Out-Null
try {
    $files = @(); $renames = @(); $checks = @()
    foreach ($name in 'setup-x64.json', 'latest-x64.json') {
        $path = Join-Path $upload $name
        if (-not (Test-Path $path)) { continue }
        $info = Get-Content $path -Raw | ConvertFrom-Json
        if ($info.version -ne $Version) {
            if ($name -eq 'setup-x64.json') { throw "$name is for $($info.version), not $Version." }
            continue
        }
        $file = Join-Path $upload $info.url
        if (-not (Test-Path $file)) { throw "$name names $($info.url), which isn't in $upload." }
        if ((Get-Item $file).Length -ne $info.size) { throw "$($info.url) isn't the size $name says." }
        if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $info.sha256) { throw "$($info.url) doesn't match the checksum in $name." }
        Copy-Item $path (Join-Path $staging "$name.new")
        $files += $file, (Join-Path $staging "$name.new")
        $renames += "mv '$remote/$name.new' '$remote/$name'"
        $checks += [pscustomobject]@{ Name = $name; Url = $info.url; Size = [long]$info.size }
    }

    Write-Output "Copying version $Version to ${server}:$remote/ ..."
    ssh $server "mkdir -p '$remote'"
    if ($LASTEXITCODE -ne 0) { throw "Couldn't reach $server." }
    scp -q @files "${server}:$remote/"
    if ($LASTEXITCODE -ne 0) { throw 'Copying the files failed; the update was not published.' }
    ssh $server ($renames -join ' && ')
    if ($LASTEXITCODE -ne 0) { throw 'The files were copied but not switched on.' }
} finally {
    Remove-Item $staging -Recurse -Force
}

foreach ($c in $checks) {
    $live = Invoke-RestMethod "$feed/$($c.Name)?check=$([DateTime]::UtcNow.Ticks)" -UseBasicParsing
    if ($live.version -ne $Version) { throw "Copied, but $feed/$($c.Name) still says $($live.version)." }
    $head = Invoke-WebRequest "$feed/$($c.Url)" -Method Head -UseBasicParsing
    if ([long]$head.Headers['Content-Length'] -ne $c.Size) { throw "$feed/$($c.Url) isn't the right size." }
}
Write-Output "Published $Version. Installed copies find it on their next check, or at once with Check for Updates."
