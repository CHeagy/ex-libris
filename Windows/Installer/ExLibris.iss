; The Ex Libris installer (Inno Setup 6). Built by build-release.ps1, which passes:
;   /DAppVersion=0.3.0  /DSourceDir=<published app folder>  /DOutputDir=<where Setup goes>
; Installs for the current user only (no administrator rights) into
; %LOCALAPPDATA%\Programs\Ex Libris, the same folder the earlier zip installer used, and
; takes over from it. In-app updates run it with /VERYSILENT /UPDATE=1, which reopens the app.
; Keep this file plain ASCII.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif

[Setup]
; Never change AppId: it's how Windows knows a new version replaces the old one.
AppId={{E9464479-47ED-4E19-A74F-33FEBE450D38}
AppName=Ex Libris
AppVersion={#AppVersion}
AppVerName=Ex Libris {#AppVersion}
AppPublisher=Ex Libris
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Ex Libris Setup
DefaultDirName={localappdata}\Programs\Ex Libris
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=ExLibris-Setup-{#AppVersion}-x64
SetupIconFile=..\ExLibris.App\Assets\ExLibris.ico
UninstallDisplayIcon={app}\ExLibris.exe
UninstallDisplayName=Ex Libris
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
; Close a running copy (it saves your place as it closes) before replacing it.
CloseApplications=yes
RestartApplications=no

[Messages]
WelcomeLabel2=This will install Ex Libris {#AppVersion}, for listening to and reading your Audiobookshelf library.%n%nIt installs just for you, with no administrator rights needed. Your sign-in, settings and downloads are kept.

[Tasks]
Name: desktopicon; Description: "Put a shortcut on the desktop"; Flags: unchecked

[InstallDelete]
; Files of the version being replaced, so none linger; and the zip installer's uninstaller.
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Ex Libris"; Filename: "{app}\ExLibris.exe"; Comment: "Listen to and read your Audiobookshelf library"
Name: "{userdesktop}\Ex Libris"; Filename: "{app}\ExLibris.exe"; Tasks: desktopicon

[Registry]
; The zip installer's Settings > Apps entry: this installer's own entry replaces it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\ExLibris"; Flags: deletekey dontcreatekey

[Run]
Filename: "{app}\ExLibris.exe"; Description: "Open Ex Libris"; Flags: nowait postinstall skipifsilent
; An in-app update: reopen the app it closed.
Filename: "{app}\ExLibris.exe"; Flags: nowait; Check: IsUpdate

[Code]
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

{ Uninstalling, once confirmed: close Ex Libris if it's open from this folder, the normal way (it
  saves your place as it closes), so none of its files are left behind locked. }
procedure CloseRunningApp;
var
  ResultCode: Integer;
  Folder: String;
begin
  Folder := ExpandConstant('{app}');
  StringChangeEx(Folder, '''', '''''', True);
  Exec('powershell.exe', '-NoProfile -WindowStyle Hidden -Command "Get-Process ExLibris -ErrorAction SilentlyContinue | ' +
       'Where-Object { $_.Path -like ''' + Folder + '\*'' } | ForEach-Object { [void]$_.CloseMainWindow(); ' +
       'if (-not $_.WaitForExit(15000)) { Stop-Process -Id $_.Id -Force } }"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

{ Uninstalling: ask whether to remove the downloads, settings and sign-in too (kept unless you say so). }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then CloseRunningApp;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    if MsgBox('Also remove Ex Libris''s downloads, settings and sign-in from this PC?' + #13#10#13#10 +
              'Choose No to keep them for next time.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{localappdata}\ExLibris'), True, True, True);
      { The sign-in is kept in Windows' Credential Locker. }
      Exec('powershell.exe', '-NoProfile -WindowStyle Hidden -Command "try { [void][Windows.Security.Credentials.PasswordVault, Windows.Security.Credentials, ContentType = WindowsRuntime]; ' +
           '$v = New-Object Windows.Security.Credentials.PasswordVault; foreach ($c in $v.FindAllByResource(''ExLibris'')) { $v.Remove($c) } } catch { }"',
           '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  end;
end;
