param(
    [string]$Destination = (Join-Path $env:LOCALAPPDATA 'Programs\Ex Libris'),
    [switch]$Quiet,
    [switch]$NoShortcuts,
    [switch]$Update,
    [int]$WaitForPid = 0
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
    if ($WaitForPid -gt 0) {
        $app = Get-Process -Id $WaitForPid -ErrorAction SilentlyContinue
        if ($app -and -not $app.WaitForExit(60000)) { Stop-Process -Id $WaitForPid -Force; Start-Sleep 1 }
    }

    $running = Get-Process ExLibris -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($Destination, [StringComparison]::OrdinalIgnoreCase) }
    $installed = Join-Path $Destination 'ExLibris.exe'
    if ($running -and (Test-Path $installed)) { Start-Process $installed '--quit' -Wait -WindowStyle Hidden -ErrorAction SilentlyContinue }
    foreach ($p in $running) {
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force }
    }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    & robocopy.exe $source $Destination /MIR /NFL /NDL /NJH /NJS /NP /R:2 /W:1 /XF Uninstall.ps1 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the files failed (robocopy code $LASTEXITCODE)." }
    Copy-Item (Join-Path $PSScriptRoot 'Uninstall.ps1') $Destination -Force
    Get-ChildItem $Destination -Recurse -File | Unblock-File

    $exe = Join-Path $Destination 'ExLibris.exe'
    $version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''

    if (-not $NoShortcuts) {
        $programs = [Environment]::GetFolderPath('Programs')
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut((Join-Path $programs 'Ex Libris.lnk'))
        $link.TargetPath = $exe
        $link.WorkingDirectory = $Destination
        $link.IconLocation = "$exe,0"
        $link.Description = 'Listen to and read your Audiobookshelf library'
        $link.Save()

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

        # Shortcut links (exlibris://play and so on) open Ex Libris.
        $links = 'HKCU:\Software\Classes\exlibris'
        New-Item -Path "$links\shell\open\command" -Force | Out-Null
        New-Item -Path "$links\DefaultIcon" -Force | Out-Null
        Set-ItemProperty -Path $links -Name '(default)' -Value 'URL:Ex Libris'
        Set-ItemProperty -Path $links -Name 'URL Protocol' -Value ''
        Set-ItemProperty -Path "$links\DefaultIcon" -Name '(default)' -Value ""$exe",0"
        Set-ItemProperty -Path "$links\shell\open\command" -Name '(default)' -Value ""$exe" "%1""
    }

    Show-Message "Ex Libris $version is installed. It's in the Start menu, and it will open now."
    if (-not $Quiet) { Start-Process $exe -WorkingDirectory $Destination }
    Write-Log 'Done'
}
catch {
    Show-Message "Ex Libris couldn't be installed:`n`n$($_.Exception.Message)" 'Error'
    exit 1
}
