; MyTweakerStudio 1.3.2 — Lightweight Bilingual Inno Setup Installer
#define AppName "MyTweakerStudio"
#define AppVersion "1.3.2"
#define AppVersionLabel "1.3.2"
#define AppPublisher "MyTweakerStudio"
#define AppExeName "MyTweakerStudio.exe"

[Setup]
AppId={{7E1B2C6F-3A9D-4E8B-9C51-5F0D2A8B4E37}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersionLabel}
AppPublisher={#AppPublisher}
AppCopyright=© 2026 MyTweakerStudio
VersionInfoVersion=1.3.2.0
VersionInfoProductVersion=1.3.2
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\MyTweakerStudio
DefaultGroupName=MyTweakerStudio
DisableProgramGroupPage=yes
DisableWelcomePage=no
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
OutputDir=..\dist
OutputBaseFilename=MyTweakerStudio-Setup-1.3.2
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
SetupIconFile=..\desktop-host\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersionLabel}
LicenseFile=EULA_ru.txt
CloseApplications=yes
CloseApplicationsFilter=MyTweakerStudio.exe
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"; LicenseFile: "EULA_ru.txt"
Name: "english"; MessagesFile: "compiler:Default.isl"; LicenseFile: "EULA_en.txt"

[CustomMessages]
russian.DesktopIconTask=Создать ярлык на рабочем столе
english.DesktopIconTask=Create a desktop shortcut
russian.AdditionalGroup=Дополнительно:
english.AdditionalGroup=Additional icons:
russian.UninstallShortcut=Удалить {#AppName}
english.UninstallShortcut=Uninstall {#AppName}
russian.LaunchAppDesc=Запустить {#AppName}
english.LaunchAppDesc=Launch {#AppName}

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalGroup}"

[Files]
Source: "..\dist\MyTweakerStudio.exe"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
Root: HKCR; Subkey: ".mtp"; ValueType: string; ValueName: ""; ValueData: "MyTweakerStudio.Plugin"; Flags: uninsdeletevalue
Root: HKCR; Subkey: ".mtp"; ValueType: string; ValueName: "Content Type"; ValueData: "application/vnd.mytweakerstudio.plugin+json"; Flags: uninsdeletevalue
Root: HKCR; Subkey: "MyTweakerStudio.Plugin"; ValueType: string; ValueName: ""; ValueData: "MyTweakerStudio Signed Plugin"; Flags: uninsdeletekey
Root: HKCR; Subkey: "MyTweakerStudio.Plugin\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExeName},0"
Root: HKCR; Subkey: "MyTweakerStudio.Plugin\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExeName}"" ""%1"""

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{group}\{cm:UninstallShortcut}"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Description: "{cm:LaunchAppDesc}"; Flags: nowait postinstall skipifsilent shellexec
