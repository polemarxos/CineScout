; The Setup of CineScout. The zip stays as it is, and only the zip is used by the app's own updates.
; ISCC /DAppVersion=1.2.3 /DSourceDir=<published folder> /O<folder> CineScout.iss
#ifndef AppVersion
  #error AppVersion
#endif

[Setup]
AppId={{6E0B7C52-3F0B-4B1E-9A55-C1E5C0077A11}
AppName=CineScout
AppVersion={#AppVersion}
AppVerName=CineScout {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://github.com/polemarxos/CineScout
AppSupportURL=https://github.com/polemarxos/CineScout/issues
VersionInfoVersion={#AppVersion}
; Only for this user, without administrator rights, unless "all users" is chosen. The app keeps its data next to itself.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
DefaultDirName={autopf}\CineScout
DisableProgramGroupPage=yes
DisableDirPage=no
UninstallDisplayIcon={app}\CineScout.exe
SetupIconFile=..\CineScout\Assets\cinescout.ico
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
Compression=lzma2/max
SolidCompression=yes
OutputBaseFilename=CineScout-Setup-{#AppVersion}
; Programs of this folder are ended below, also those without a window.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "el"; MessagesFile: "compiler:Languages\Greek.isl"

[CustomMessages]
en.DeleteAll=Delete your data too: your list, what you watched, the settings, and Prowlarr with its indexers?%n%nChoose No to keep them for the next installation. Downloaded videos always stay.
el.DeleteAll=Να διαγραφούν και τα δεδομένα σου: η λίστα, όσα είδες, οι ρυθμίσεις και το Prowlarr με τους indexers του;%n%nΔιάλεξε «Όχι» για να μείνουν για την επόμενη εγκατάσταση. Τα βίντεο που κατέβασες μένουν πάντα.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; In an installation for all users the app must still be able to update itself and to write its data.
Name: "{app}"; Permissions: users-modify; Check: IsAdminInstallMode
Name: "{app}"; Check: not IsAdminInstallMode

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\data\*,\tools\Prowlarr\*,\tools\Prowlarr-data\*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\CineScout"; Filename: "{app}\CineScout.exe"
Name: "{autodesktop}\CineScout"; Filename: "{app}\CineScout.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\CineScout.exe"; Description: "{cm:LaunchProgram,CineScout}"; Flags: nowait postinstall skipifsilent

[Code]
{ Ends every program that runs from the folder: CineScout, its network engine and its Prowlarr. }
procedure StopAll(Folder: String);
var
  Code: Integer;
begin
  StringChangeEx(Folder, '''', '''''', True);
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$d = ''' + AddBackslash(Folder) + '''; foreach ($i in 1..3) { ' +
    'Get-Process CineScout, cinescout-net, Prowlarr, Prowlarr.Console -ErrorAction SilentlyContinue | ' +
    'Where-Object { $_.Path -and $_.Path.StartsWith($d, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force; Start-Sleep -Milliseconds 700 }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\CineScout.exe')) then
    StopAll(ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  App: String;
  Code: Integer;
  Everything: Boolean;
begin
  App := ExpandConstant('{app}');
  if Step = usUninstall then
  begin
    StopAll(App);
    { Starting with Windows and the firewall rule are taken back by the app itself. Only that may ask for administrator rights. }
    if UninstallSilent then
      Exec(App + '\CineScout.exe', '--uninstall silent', App, SW_HIDE, ewWaitUntilTerminated, Code)
    else
      Exec(App + '\CineScout.exe', '--uninstall', App, SW_HIDE, ewWaitUntilTerminated, Code);
    Everything := (not UninstallSilent) and (MsgBox(CustomMessage('DeleteAll'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES);
    { What came after the installation: Prowlarr itself, leftovers of updates, and only after a yes the data. }
    DelTree(App + '\tools\Prowlarr', True, True, True);
    DelTree(App + '\data\update', True, True, True);
    DelTree(App + '\data\stream', True, True, True);
    DelTree(App + '\data\stream-prowlarr', True, True, True);
    if Everything then
    begin
      DelTree(App + '\data', True, True, True);
      DelTree(App + '\tools\Prowlarr-data', True, True, True);
      DeleteFile(App + '\tools\prowlarr-defaults.zip');
    end;
  end;
  if Step = usPostUninstall then
  begin
    { Files that a later version brought by its own update. Only in a folder that is surely ours. }
    if CompareText(ExtractFileName(App), 'CineScout') = 0 then
    begin
      DelTree(App + '\*.dll', False, True, False);
      DelTree(App + '\CineScout*.*', False, True, False);
      DelTree(App + '\libvlc', True, True, True);
      DelTree(App + '\tools\*.exe', False, True, False);
      DelTree(App + '\tools\*.cmd', False, True, False);
    end;
    RemoveDir(App + '\tools');
    RemoveDir(App);
  end;
end;
