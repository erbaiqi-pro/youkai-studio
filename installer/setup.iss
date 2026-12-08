; YOUKAI 创作工具箱 | 作者：二百七 | SPDX-License-Identifier: MIT
#ifndef AppVersion
  #error Run build_installer.ps1 to read VERSION and build the installer.
#endif
#define AppName "YOUKAI 创作工具箱"

[Setup]
AppId=com.youkai.studio.desktop
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=二百七
AppCopyright=Copyright (c) 2026 二百七
VersionInfoVersion={#AppFileVersion}
VersionInfoCompany=二百七
VersionInfoDescription={#AppName} 安装程序
DefaultDirName={localappdata}\Programs\YOUKAI Studio
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\发布
OutputBaseFilename=YOUKAI_创作工具箱_{#AppVersion}_安装包
SetupIconFile=..\assets\youkai.ico
WizardStyle=modern
ShowLanguageDialog=no
Compression=lzma2/fast
SolidCompression=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\YOUKAI.exe
CloseApplications=yes
RestartApplications=no
ExtraDiskSpaceRequired=650000000
InfoBeforeFile=INSTALL-NOTE.txt

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"; LicenseFile: "..\licenses\MIT-zh-CN.txt"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："

[Files]
; The application contains its full compressed offline payload already.
Source: "..\发布\YOUKAI_完整版.exe"; DestDir: "{app}"; DestName: "YOUKAI.exe"; Flags: ignoreversion nocompression
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; DestName: "使用说明.md"; Flags: ignoreversion
Source: "..\release\YOUKAI\使用说明\*"; DestDir: "{app}\使用说明"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\发布\YOUKAI\第三方许可\*"; DestDir: "{app}\第三方许可"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\发布\YOUKAI\modules\autoalign\第三方许可\*"; DestDir: "{app}\第三方许可\自动铺量"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\YOUKAI.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\YOUKAI.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{group}\使用说明"; Filename: "{app}\使用说明.md"
Name: "{group}\许可与作者说明"; Filename: "{app}\licenses\MIT-zh-CN.txt"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\YOUKAI.exe"; Description: "启动 {#AppName}"; Flags: nowait postinstall skipifsilent
