#ifndef MyAppVersion
  #define MyAppVersion "1.7.0"
#endif
#ifndef MyPublishDir
  #define MyPublishDir "..\artifacts\publish\" + MyAppVersion + "\win-x64-zh-Hans"
#endif

#ifndef MyOutputDir
  #define MyOutputDir "..\..\..\artifacts"
#endif
#define MyAppName "Yreader Match"
#define MyAppPublisher "Yreader"
#define MyAppExeName "Yreader.exe"

[Setup]
AppId={{29D70799-7048-45C3-84BB-73CDBAFD49C9}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\Yreader Match
DefaultGroupName=Yreader Match
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#MyOutputDir}
OutputBaseFilename=Yreader-Match-{#MyAppVersion}-win-x64-setup
SetupIconFile=..\src\Yreader.App\Assets\Yreader.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19044
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "chinesesimp"; MessagesFile: "Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "其他选项："; Flags: unchecked

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Excludes: "portable.flag,Data,Data\*,UserData,UserData\*,UserDataBackups,UserDataBackups\*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Yreader Match"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\Yreader Match"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 Yreader Match"; Flags: nowait postinstall skipifsilent
