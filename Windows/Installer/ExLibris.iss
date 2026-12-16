; Plain ASCII only.
#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif

[Setup]
; Never change AppId.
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
CloseApplications=yes
RestartApplications=no

[Messages]
WelcomeLabel2=This will install Ex Libris {#AppVersion}, for listening to and reading your Audiobookshelf library.%n%nIt installs just for you, with no administrator rights needed. Your sign-in, settings and downloads are kept.

[Tasks]
Name: desktopicon; Description: "Put a shortcut on the desktop"; Flags: unchecked

[InstallDelete]
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Ex Libris"; Filename: "{app}\ExLibris.exe"; Comment: "Listen to and read your Audiobookshelf library"
Name: "{userdesktop}\Ex Libris"; Filename: "{app}\ExLibris.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\ExLibris"; Flags: deletekey dontcreatekey
; Shortcut links (exlibris://play and so on) open Ex Libris.
Root: HKCU; Subkey: "Software\Classes\exlibris"; ValueType: string; ValueName: ""; ValueData: "URL:Ex Libris"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\exlibris"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\exlibris\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\ExLibris.exe"",0"
Root: HKCU; Subkey: "Software\Classes\exlibris\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\ExLibris.exe"" ""%1"""

[Run]
Filename: "{app}\ExLibris.exe"; Description: "Open Ex Libris"; Flags: nowait postinstall skipifsilent
Filename: "{app}\ExLibris.exe"; Flags: nowait; Check: IsUpdate

[Code]
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

procedure CloseRunningApp;
var
  ResultCode: Integer;
  Folder: String;
begin
  { Ask the running copy to quit (saving the listening position), even while it waits by the clock with no window. }
  if FileExists(ExpandConstant('{app}\ExLibris.exe')) then
    Exec(ExpandConstant('{app}\ExLibris.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Folder := ExpandConstant('{app}');
  StringChangeEx(Folder, '''', '''''', True);
  Exec('powershell.exe', '-NoProfile -WindowStyle Hidden -Command "Get-Process ExLibris -ErrorAction SilentlyContinue | ' +
       'Where-Object { $_.Path -like ''' + Folder + '\*'' } | ForEach-Object { [void]$_.CloseMainWindow(); ' +
       'if (-not $_.WaitForExit(15000)) { Stop-Process -Id $_.Id -Force } }"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    CloseRunningApp;
    { Forget the notification registration and starting with Windows. }
    Exec(ExpandConstant('{app}\ExLibris.exe'), '--unregister', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Ex Libris');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', 'Ex Libris');
  end;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    if MsgBox('Also remove Ex Libris''s downloads, settings and sign-in from this PC?' + #13#10#13#10 +
              'Choose No to keep them for next time.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{localappdata}\ExLibris'), True, True, True);
      Exec('powershell.exe', '-NoProfile -WindowStyle Hidden -Command "try { [void][Windows.Security.Credentials.PasswordVault, Windows.Security.Credentials, ContentType = WindowsRuntime]; ' +
           '$v = New-Object Windows.Security.Credentials.PasswordVault; foreach ($c in $v.FindAllByResource(''ExLibris'')) { $v.Remove($c) } } catch { }"',
           '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  end;
end;
