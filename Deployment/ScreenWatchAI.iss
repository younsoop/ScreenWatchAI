
#define MyAppName "ScreenWatch AI"
#define MyAppVersion "0.6.0"
#define MyAppExeName "ScreenWatchAI.exe"

[Setup]
AppId=ScreenWatchAI
AppName={#MyAppName}
AppVersion={#MyAppVersion}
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
Filename: "{app}\{#MyAppExeName}"; Description: "Run ScreenWatch AI"; Flags: nowait postinstall skipifsilent
