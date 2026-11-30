#include "..\dist\publish\AppInfo.iss"

[Setup]
AppId={{{#AppId}}
AppName=SnowMira
AppVersion={#AppVersion}
AppPublisher=SnowLuma
AppPublisherURL={#RepositoryUrl}
DefaultDirName={autopf}\SnowMira
DefaultGroupName=SnowMira
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=SnowMira-Setup-{#AppVersion}-x64
SetupIconFile=..\assets\brand\favicon.ico
UninstallDisplayIcon={app}\SnowMira.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: unchecked

[Files]
Source: "..\dist\publish\*"; DestDir: "{app}"; Excludes: "AppInfo.iss"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\SnowMira"; Filename: "{app}\SnowMira.exe"
Name: "{autodesktop}\SnowMira"; Filename: "{app}\SnowMira.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Classes\snowmra"; ValueType: string; ValueName: ""; ValueData: "URL:SnowMira Protocol"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\snowmra"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\snowmra\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\SnowMira.exe,0"
Root: HKCU; Subkey: "Software\Classes\snowmra\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SnowMira.exe"" ""%1"""

[Run]
Filename: "{app}\SnowMira.exe"; Description: "启动 SnowMira"; Flags: nowait postinstall skipifsilent
