
#define MyAppName "ScreenWatch AI"
#ifndef MyAppVersion
  #define MyAppVersion "0.8.5"
#endif
#define MyAppExeName "ScreenWatchAI.exe"

[Setup]
AppId=ScreenWatchAI
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}.0
DefaultDirName={localappdata}\Programs\ScreenWatchAI
DefaultGroupName=ScreenWatch AI
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=ScreenWatchAI_v{#MyAppVersion}_Setup
SetupIconFile=..\Web\screenwatch.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Tasks]
Name: "desktopicon"; Description: "Create desktop shortcut"; Flags: unchecked

[Files]
Source: "..\release-output\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\ScreenWatch AI"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\ScreenWatch AI"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Run ScreenWatch AI"; Flags: nowait postinstall skipifsilent; Check: IsNormalInstall
Filename: "{app}\{#MyAppExeName}"; Flags: nowait skipifsilent; Check: IsUpdateInstall

[Code]
const
  AppMutexName = 'Local\ScreenWatchAI';
  ShutdownEventName = 'Local\ScreenWatchAI.InstallShutdown';
  EventModifyState = 2;

function OpenEvent(Access: LongWord; InheritHandle: LongWord; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SignalEvent(EventHandle: THandle): LongWord;
  external 'SetEvent@kernel32.dll stdcall';
function ReleaseHandle(Handle: THandle): LongWord;
  external 'CloseHandle@kernel32.dll stdcall';

function WaitForAppExit(Ticks: Integer): Boolean;
var
  I: Integer;
begin
  for I := 1 to Ticks do
  begin
    if not CheckForMutexes(AppMutexName) then
    begin
      Result := True;
      Exit;
    end;
    Sleep(250);
  end;
  Result := not CheckForMutexes(AppMutexName);
end;

// Request graceful shutdown before Restart Manager attempts to close files.
// Do not force-kill the program or shared WebView2 processes.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  EventHandle: THandle;
begin
  Result := '';
  if not CheckForMutexes(AppMutexName) then Exit;
  // In-app update starts Setup just before the old app exits.
  if ExpandConstant('{param:SCREENWATCHUPDATE|0}') = '1' then
    if WaitForAppExit(40) then Exit;
  EventHandle := OpenEvent(EventModifyState, 0, ShutdownEventName);
  if EventHandle <> 0 then
  begin
    try
      SignalEvent(EventHandle);
    finally
      ReleaseHandle(EventHandle);
    end;
    if WaitForAppExit(120) then Exit;
  end;
  if not WizardSilent then
  begin
    if MsgBox('ScreenWatch AI is still running. Save your work, then right-click the ScreenWatch AI tray icon and choose Exit. Click OK after closing it, or Cancel to stop installation.',
      mbInformation, MB_OKCANCEL) = IDOK then
      if WaitForAppExit(40) then Exit;
  end;
  Result := 'ScreenWatch AI is still running. Close it from the system tray before installing. No files have been replaced.';
end;

function IsUpdateInstall(): Boolean;
begin
  Result := ExpandConstant('{param:SCREENWATCHUPDATE|0}') = '1';
end;

function IsNormalInstall(): Boolean;
begin
  Result := not IsUpdateInstall();
end;
