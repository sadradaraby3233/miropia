#ifndef KaboombaVersion
  #error Pass /DKaboombaVersion=x.y.z when compiling setup
#endif

[Setup]
AppId={{8D1B3F05-49D6-46CA-848A-463117914903}
AppName=Miropia
AppVersion={#KaboombaVersion}
AppVerName=Miropia {#KaboombaVersion}
AppPublisher=Miropia
DefaultDirName={localappdata}\Programs\Kaboomba
DefaultGroupName=Miropia
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\OpenWorld.Client.exe
OutputDir=..\release-output
OutputBaseFilename=Miropia-Setup-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
SetupLogging=yes

[Files]
; The workflow stages only shipped application data. No players, settings,
; keys, admin lists, build credentials, or logs enter this directory.
Source: "..\release-stage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Miropia"; Filename: "{app}\OpenWorld.Client.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\OpenWorld.Client.exe"; Description: "Play Miropia"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent
