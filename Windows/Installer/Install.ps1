# Installs Ex Libris for the current Windows user: copies the app to
# %LOCALAPPDATA%\Programs\Ex Libris, adds it to the Start menu, and lists it in
# Settings > Apps so it can be uninstalled there. Needs no administrator rights.
# Run by "Install Ex Libris.cmd" next to it. Installing again updates it in place.
# Sign-in, settings and downloads live in %LOCALAPPDATA%\ExLibris and are kept.
param(
    [string]$Destination = (Join-Path $env:LOCALAPPDATA 'Programs\Ex Libris'),
    [switch]$Quiet,          # no message boxes, no launch (for testing)
    [switch]$NoShortcuts,    # skip the Start menu and Settings > Apps entries (for testing)
    [switch]$Update,         # run by the app to update itself: no messages unless it fails, reopen after
    [int]$WaitForPid = 0     # with -Update: the app's process, which closes by itself first
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$logFile = Join-Path $env:LOCALAPPDATA 'ExLibris\Logs\update.log'
function Write-Log([string]$Text) {
    if (-not $Update) { return }
    try { Add-Content -Path $logFile -Value ("{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $Text) } catch { }
}

function Show-Message([string]$Text, [string]$Icon = 'Information') {
    Write-Log $Text
    if ($Quiet -or ($Update -and $Icon -eq 'Information')) { Write-Output $Text; return }
    [void][System.Windows.Forms.MessageBox]::Show($Text, 'Ex Libris', 'OK', $Icon)
}

$source = Join-Path $PSScriptRoot 'app'
if (-not (Test-Path (Join-Path $source 'ExLibris.exe'))) {
    Show-Message ("The app's files aren't next to this installer.`n`n" +
        "If you opened the zip without extracting it, right-click the zip, choose Extract All, " +
        "then run Install Ex Libris from the extracted folder.") 'Warning'
    exit 1
}

try {
    Write-Log "Updating $Destination from $source"
    # In an update, the app closes itself after starting this: wait for it.
    if ($WaitForPid -gt 0) {
        $app = Get-Process -Id $WaitForPid -ErrorAction SilentlyContinue
        if ($app -and -not $app.WaitForExit(60000)) { Stop-Process -Id $WaitForPid -Force; Start-Sleep 1 }
    }

    # A copy running from the install folder would lock its files: close it the normal
    # way, which saves your place in what's playing.
    $running = Get-Process ExLibris -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($Destination, [StringComparison]::OrdinalIgnoreCase) }
    foreach ($p in $running) {
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force }
    }

    # Copy the app, removing files an older version had that this one doesn't.
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    & robocopy.exe $source $Destination /MIR /NFL /NDL /NJH /NJS /NP /R:2 /W:1 /XF Uninstall.ps1 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the files failed (robocopy code $LASTEXITCODE)." }
    Copy-Item (Join-Path $PSScriptRoot 'Uninstall.ps1') $Destination -Force
    Get-ChildItem $Destination -Recurse -File | Unblock-File

    $exe = Join-Path $Destination 'ExLibris.exe'
    $version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''

    if (-not $NoShortcuts) {
        # Start menu
        $programs = [Environment]::GetFolderPath('Programs')
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut((Join-Path $programs 'Ex Libris.lnk'))
        $link.TargetPath = $exe
        $link.WorkingDirectory = $Destination
        $link.IconLocation = "$exe,0"
        $link.Description = 'Listen to and read your Audiobookshelf library'
        $link.Save()

        # Settings > Apps
        $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ExLibris'
        New-Item -Path $key -Force | Out-Null
        $sizeKB = [int]((Get-ChildItem $Destination -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
        $uninstall = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$Destination\Uninstall.ps1`""
        $values = @{
            DisplayName = 'Ex Libris'; DisplayVersion = $version; DisplayIcon = "$exe,0"
            InstallLocation = $Destination; UninstallString = $uninstall; QuietUninstallString = "$uninstall -Quiet"
            InstallDate = (Get-Date -Format 'yyyyMMdd')
        }
        foreach ($name in $values.Keys) { Set-ItemProperty -Path $key -Name $name -Value $values[$name] }
        Set-ItemProperty -Path $key -Name EstimatedSize -Value $sizeKB -Type DWord
        Set-ItemProperty -Path $key -Name NoModify -Value 1 -Type DWord
        Set-ItemProperty -Path $key -Name NoRepair -Value 1 -Type DWord
    }

    Show-Message "Ex Libris $version is installed. It's in the Start menu, and it will open now."
    if (-not $Quiet) { Start-Process $exe -WorkingDirectory $Destination }
    Write-Log 'Done'
}
catch {
    Show-Message "Ex Libris couldn't be installed:`n`n$($_.Exception.Message)" 'Error'
    exit 1
}
