#define AppVersion GetEnv("SNOWMIRA_VERSION")
#if AppVersion == ""
#define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6C0B8E54-3F0D-4C5B-9A52-5A0C7D1E2B11}
AppName=SnowMira
AppVersion={#AppVersion}
AppPublisher=SnowLuma
AppPublisherURL=https://github.com/SnowLuma/SnowMira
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
Source: "..\dist\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\SnowMira"; Filename: "{app}\SnowMira.exe"
Name: "{autodesktop}\SnowMira"; Filename: "{app}\SnowMira.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SnowMira.exe"; Description: "启动 SnowMira"; Flags: nowait postinstall skipifsilent
