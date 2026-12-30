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
[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
[InstallDelete]
Type: filesandordirs; Name: "{app}\*"
[Icons]
Name: "{autoprograms}\LUMEN"; Filename: "{app}\Lumen.exe"
[Run]
Filename: "{app}\Lumen.exe"; Description: "{cm:LaunchProgram,LUMEN}"; Flags: nowait postinstall skipifsilent
