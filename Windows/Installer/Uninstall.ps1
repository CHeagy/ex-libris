param([switch]$Quiet)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$folder = $PSScriptRoot

try {
    if (-not $Quiet) {
        $answer = [System.Windows.Forms.MessageBox]::Show(
            "Uninstall Ex Libris?`n`nAlso remove its downloads, settings and sign-in from this PC? " +
            "Choose No to keep them for next time.", 'Uninstall Ex Libris', 'YesNoCancel', 'Question', 'Button2')
        if ($answer -eq 'Cancel') { exit 0 }
        $removeData = $answer -eq 'Yes'
    } else { $removeData = $false }

    foreach ($p in Get-Process ExLibris -ErrorAction SilentlyContinue) {
        if (-not $p.Path -or -not $p.Path.StartsWith($folder, [StringComparison]::OrdinalIgnoreCase)) { continue }
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(15000)) { Stop-Process -Id $p.Id -Force }
    }

    Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Ex Libris.lnk') -ErrorAction SilentlyContinue
    Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ExLibris' -Recurse -ErrorAction SilentlyContinue

    if ($removeData) {
        Remove-Item (Join-Path $env:LOCALAPPDATA 'ExLibris') -Recurse -Force -ErrorAction SilentlyContinue
        try {
            [void][Windows.Security.Credentials.PasswordVault, Windows.Security.Credentials, ContentType = WindowsRuntime]
            $vault = New-Object Windows.Security.Credentials.PasswordVault
            foreach ($c in $vault.FindAllByResource('ExLibris')) { $vault.Remove($c) }
        } catch { }
    }

    Set-Location $env:TEMP
    Remove-Item $folder -Recurse -Force
    if (-not $Quiet) { [void][System.Windows.Forms.MessageBox]::Show('Ex Libris has been uninstalled.', 'Ex Libris') }
}
catch {
    if (-not $Quiet) { [void][System.Windows.Forms.MessageBox]::Show("Ex Libris couldn't be fully uninstalled:`n`n$($_.Exception.Message)", 'Ex Libris', 'OK', 'Error') }
    exit 1
}
