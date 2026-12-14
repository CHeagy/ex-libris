@echo off
rem Installs Ex Libris for this Windows user. See Install.ps1.
if not exist "%~dp0app\ExLibris.exe" goto notextracted
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0Install.ps1"
goto :eof
:notextracted
powershell.exe -NoProfile -WindowStyle Hidden -Command "Add-Type -AssemblyName System.Windows.Forms; [void][System.Windows.Forms.MessageBox]::Show('Extract the zip first: right-click it, choose Extract All, then run Install Ex Libris from the extracted folder.', 'Ex Libris')"
