; Builds DeviceMacro-Setup.exe with Inno Setup 6:
;   ISCC /DAppVersion=1.2.3 installer\DeviceMacro.iss
; It installs for the current user only. No administrator rights are needed, and the program can
; keep updating itself in place because the folder belongs to the user.
#ifndef AppVersion
  #error Give the version with /DAppVersion
#endif

[Setup]
; Never change AppId: Windows and later installers know the program by it. SystemIntegration.cs uses it too.
AppId=DeviceMacro
AppName=DeviceMacro
AppVersion={#AppVersion}
AppVerName=DeviceMacro {#AppVersion}
AppPublisher=D1abetus
AppPublisherURL=https://github.com/D1abetus/DeviceMacro
VersionInfoVersion={#AppVersion}
UninstallDisplayName=DeviceMacro
UninstallDisplayIcon={app}\DeviceMacro.exe
PrivilegesRequired=lowest
DefaultDirName={autopf}\DeviceMacro
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; The code below asks a running DeviceMacro to quit, so that it gives the devices their own settings back.
CloseApplications=no
SetupIconFile=..\src\DeviceMacro.App\icon.ico
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir=..\publish
OutputBaseFilename=DeviceMacro-Setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fi"; MessagesFile: "compiler:Languages\Finnish.isl"

[CustomMessages]
en.StillRunning=DeviceMacro is still running. Right-click its icon next to the clock and choose Quit. Then press Retry.
fi.StillRunning=DeviceMacro on vielä käynnissä. Napsauta sen kuvaketta kellon vieressä hiiren oikealla painikkeella ja valitse Quit. Paina sitten Yritä uudelleen.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\publish\DeviceMacro.exe"; DestDir: "{app}"; Flags: replacesameversion
Source: "..\THIRD-PARTY.txt"; DestDir: "{app}"

[Icons]
Name: "{autoprograms}\DeviceMacro"; Filename: "{app}\DeviceMacro.exe"
Name: "{autodesktop}\DeviceMacro"; Filename: "{app}\DeviceMacro.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DeviceMacro.exe"; Description: "{cm:LaunchProgram,DeviceMacro}"; Flags: nowait postinstall skipifsilent

[Registry]
; Made by the program itself, when the person chooses that it opens with Windows. Here only so that uninstalling removes it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DeviceMacro"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "DeviceMacro"; Flags: uninsdeletevalue dontcreatekey

; The name and picture of its notifications, made when a macro shows one.
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\DeviceMacro"; ValueType: none; Flags: uninsdeletekey dontcreatekey

[UninstallDelete]
; Left by the program's own updates.
Type: files; Name: "{app}\DeviceMacro.exe.old"
Type: files; Name: "{app}\DeviceMacro.exe.new"
; The speech model, which the program downloads again when it is needed.
Type: filesandordirs; Name: "{localappdata}\DeviceMacro\model"
Type: files; Name: "{localappdata}\DeviceMacro\notification.png"
Type: dirifempty; Name: "{localappdata}\DeviceMacro"

[Code]
const
  RunningMutex = 'Local\DeviceMacro.Running';
  QuitEvent = 'Local\DeviceMacro.Quit';
  EVENT_MODIFY_STATE = 2;

function OpenEvent(Access: LongWord; Inherit: LongInt; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): LongInt;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): LongInt;
  external 'CloseHandle@kernel32.dll stdcall';

function QuitProgram: Boolean;
var
  Event: THandle;
  I: Integer;
begin
  Result := not CheckForMutexes(RunningMutex);
  if Result then Exit;
  { Versions before 0.10 do not have this event. They must be closed by hand. }
  Event := OpenEvent(EVENT_MODIFY_STATE, 0, QuitEvent);
  if Event <> 0 then
  begin
    SetEvent(Event);
    CloseHandle(Event);
    for I := 1 to 60 do
    begin
      if not CheckForMutexes(RunningMutex) then Break;
      Sleep(250);
    end;
  end;
  while CheckForMutexes(RunningMutex) do
    if SuppressibleMsgBox(CustomMessage('StillRunning'), mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then Exit;
  { The file is free a moment after the program lets go of the mutex. }
  Sleep(1000);
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not QuitProgram then Result := CustomMessage('StillRunning');
end;

function InitializeUninstall: Boolean;
begin
  Result := QuitProgram;
end;
