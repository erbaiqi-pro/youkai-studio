#define AppVersion "1.1.1"
[Setup]
AppId={{64D60C56-801C-4A56-91CE-1E35F02D89E8}
AppName=YOUKAI AUTO-ALIGN
AppVersion={#AppVersion}
AppVerName=YOUKAI AUTO-ALIGN 1.1.1 beta
AppPublisher=YOUKAI
DefaultDirName={localappdata}\Programs\YOUKAI
DefaultGroupName=YOUKAI
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=YOUKAI-Setup-1.1.1-beta-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=assets\youkai.ico
UninstallDisplayIcon={app}\YOUKAI.exe
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
InfoBeforeFile=installer_readme.txt

[Languages]
Name: "chinesesimp"; MessagesFile: "..\build\resources\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："

[Files]
Source: "..\build\release\YOUKAI\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\YOUKAI 自动铺量"; Filename: "{app}\YOUKAI.exe"; IconFilename: "{app}\youkai.ico"; IconIndex: 0
Name: "{group}\YOUKAI 使用说明"; Filename: "{app}\使用说明.html"
Name: "{autodesktop}\YOUKAI 自动铺量"; Filename: "{app}\YOUKAI.exe"; IconFilename: "{app}\youkai.ico"; IconIndex: 0; Tasks: desktopicon

[Run]
Filename: "{app}\YOUKAI.exe"; Description: "启动 YOUKAI"; Flags: nowait postinstall skipifsilent

; No wildcard uninstall deletion: user-created material and AppData logs are retained.
