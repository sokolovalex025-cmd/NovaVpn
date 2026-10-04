#define MyAppName "NOVA VPN"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "NOVA"
#define MyAppExeName "NovaVpn.exe"

[Setup]
AppId={{9A9B7E6E-4D4B-4E7C-9E3A-6D2A7E6C1B01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\NOVA VPN
DefaultGroupName=NOVA VPN
OutputDir=installer
OutputBaseFilename=NOVA-VPN-Setup-x64
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64
ArchitecturesAllowed=x64compatible
PrivilegesRequired=admin
UninstallDisplayIcon={app}\{#MyAppExeName}
WizardStyle=modern\nSetupIconFile=nova.ico
DisableProgramGroupPage=yes

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\NOVA VPN"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\NOVA VPN"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные ярлыки:"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить NOVA VPN"; Flags: nowait postinstall skipifsilent
