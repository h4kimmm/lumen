; Installer per utente: non chiede diritti di amministratore.
#ifndef Versione
  #define Versione "0.8.0"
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
Root: HKCU; Subkey: "Software\Lumen\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Guarda e organizza le tue foto e i tuoi video"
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
Root: HKCU; Subkey: "Software\Classes\.dng\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".dng"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".dng"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.cr2\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".cr2"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".cr2"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.cr3\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".cr3"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".cr3"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.crw\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".crw"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".crw"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.nef\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".nef"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".nef"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.nrw\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".nrw"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".nrw"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.arw\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".arw"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".arw"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.sr2\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".sr2"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".sr2"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.srf\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".srf"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".srf"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.raf\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".raf"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".raf"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.orf\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".orf"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".orf"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.rw2\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".rw2"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".rw2"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.rwl\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".rwl"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".rwl"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.pef\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".pef"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".pef"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.srw\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".srw"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".srw"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.x3f\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".x3f"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".x3f"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.3fr\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".3fr"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".3fr"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.fff\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".fff"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".fff"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.iiq\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".iiq"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".iiq"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.erf\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".erf"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".erf"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.mrw\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mrw"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mrw"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.kdc\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".kdc"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".kdc"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.dcr\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".dcr"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".dcr"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.mef\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mef"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mef"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\.mos\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Foto"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mos"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mos"; ValueData: "LUMEN.Foto"
Root: HKCU; Subkey: "Software\Classes\LUMEN.Video"; ValueType: string; ValueData: "Video"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LUMEN.Video\DefaultIcon"; ValueType: string; ValueData: "{app}\Lumen.exe,0"
Root: HKCU; Subkey: "Software\Classes\LUMEN.Video\shell\open\command"; ValueType: string; ValueData: """{app}\Lumen.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\.mp4\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mp4"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mp4"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.m4v\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".m4v"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".m4v"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.mov\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mov"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mov"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.3gp\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".3gp"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".3gp"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.3g2\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".3g2"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".3g2"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.avi\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".avi"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".avi"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.wmv\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".wmv"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".wmv"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.mkv\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mkv"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mkv"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.mts\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".mts"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mts"; ValueData: "LUMEN.Video"
Root: HKCU; Subkey: "Software\Classes\.m2ts\OpenWithProgids"; ValueType: string; ValueName: "LUMEN.Video"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\Lumen.exe\SupportedTypes"; ValueType: string; ValueName: ".m2ts"; ValueData: ""
Root: HKCU; Subkey: "Software\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".m2ts"; ValueData: "LUMEN.Video"
[Run]
Filename: "{app}\Lumen.exe"; Description: "{cm:LaunchProgram,LUMEN}"; Flags: nowait postinstall skipifsilent
