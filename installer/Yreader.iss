#ifndef MyAppVersion
  #define MyAppVersion "0.1.59"
#endif
#ifndef MyPublishDir
  #define MyPublishDir "..\artifacts\publish\" + MyAppVersion + "\win-x64-zh-Hans"
#endif

#define MyAppName "Yreader"
#define MyAppPublisher "Yreader"
#define MyAppExeName "Yreader.exe"

[Setup]
AppId={{6E12C5D8-1D6B-4D02-9A2F-54B72118101D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\Yreader
DefaultGroupName=Yreader
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\artifacts
OutputBaseFilename=Yreader-{#MyAppVersion}-win-x64-setup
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
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Yreader"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\Yreader"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 Yreader"; Flags: nowait postinstall skipifsilent
