; Installer per utente: non chiede diritti di amministratore.
#ifndef Versione
  #define Versione "0.1.0"
#endif
[Setup]
AppId={{7D2B6E0B-3C0B-4B0E-9C39-6E1B5C5B8A41}
AppName=LUMEN
AppVersion={#Versione}
AppPublisher=LUMEN
DefaultDirName={localappdata}\Programs\Lumen
DefaultGroupName=LUMEN
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=LUMEN-{#Versione}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Lumen.App\Assets\lumen.ico
UninstallDisplayIcon={app}\Lumen.exe
CloseApplications=yes
ChangesAssociations=yes
[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
[InstallDelete]
Type: filesandordirs; Name: "{app}\*"
[Icons]
Name: "{autoprograms}\LUMEN"; Filename: "{app}\Lumen.exe"
[Registry]
; LUMEN compare in "Apri con" e tra le app predefinite, ma non prende il posto di nessuna: lo decide chi lo usa.
Root: HKCU; Subkey: "Software\Classes\LUMEN.Foto"; ValueType: string; ValueData: "Foto"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LUMEN.Foto\DefaultIcon"; ValueType: string; ValueData: "{app}\Lumen.exe,0"
Root: HKCU; Subkey: "Software\Classes\LUMEN.Foto\shell\open\command"; ValueType: string; ValueData: """{app}\Lumen.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "LUMEN"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\shell\open\command"; ValueType: string; ValueData: """{app}\Lumen.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Lumen\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "LUMEN"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Lumen\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Guarda e organizza le tue foto"
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "LUMEN"; ValueData: "Software\Lumen\Capabilities"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.jpg\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".jpg"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpg"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.jpeg\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".jpeg"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpeg"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.png\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".png"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".png"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.webp\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".webp"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".webp"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.heic\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".heic"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".heic"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.heif\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".heif"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".heif"; ValueData: "LUMEN.Foto"
[Run]
Filename: "{app}\Lumen.exe"; Description: "{cm:LaunchProgram,LUMEN}"; Flags: nowait postinstall skipifsilent
