; ============================================================================
;  Direxa.iss — Inno Setup script for a shareable Windows installer.
;  Packages the self-contained publish output (dist\Direxa) into a single
;  Setup .exe that installs to Program Files with Start Menu + optional Desktop
;  shortcuts, and a proper uninstaller.
; ============================================================================

#define MyAppName "Direxa"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Direxa"
#define MyAppExeName "Direxa.exe"
#define SourceDir "..\dist\Direxa"
#define MyAppIcon "..\src\Direxa.App\Assets\Direxa.ico"

[Setup]
; A stable unique AppId so upgrades replace cleanly. (Generated once for Direxa.)
AppId={{7B2C6E14-9D3A-4F58-AE21-3C4D5E6F7A80}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppVerName={#MyAppName} {#MyAppVersion}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile={#MyAppIcon}
OutputDir=..\dist
OutputBaseFilename=Direxa-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Installing to Program Files + the app's own DLL injection need elevation.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Recursively pack the entire self-contained publish folder.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
