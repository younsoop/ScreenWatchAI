
#define MyAppName "ScreenWatch AI"
#ifndef MyAppVersion
  #define MyAppVersion "0.8.3"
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
function IsUpdateInstall(): Boolean;
begin
  Result := ExpandConstant('{param:SCREENWATCHUPDATE|0}') = '1';
end;

function IsNormalInstall(): Boolean;
begin
  Result := not IsUpdateInstall();
end;
