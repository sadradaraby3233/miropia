#ifndef QaStage
  #error Set QaStage to the isolated Windows QA payload directory
#endif
#ifndef QaOut
  #error Set QaOut to the QA output directory
#endif

[Setup]
AppId={{FC47AE80-A6B3-4043-AEA6-C43B1B93B3AD}
AppName=Openworld NVGT Private QA
AppVersion=0.0.1
AppPublisher=Miropia
DefaultDirName={localappdata}\Programs\Openworld NVGT Private QA
DefaultGroupName=Openworld NVGT Private QA
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\client\main.exe
OutputDir={#QaOut}
OutputBaseFilename=Openworld-NVGT-Private-QA-Setup-win-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
SetupLogging=yes

[Files]
Source: "{#QaStage}\client\*"; DestDir: "{app}\client"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#QaStage}\server\server.exe"; DestDir: "{app}\server"; Flags: ignoreversion
Source: "{#QaStage}\server\motd.txt"; DestDir: "{app}\server"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#QaStage}\server\items\*"; DestDir: "{app}\server\items"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs
Source: "{#QaStage}\server\map\*"; DestDir: "{app}\server\map"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs
Source: "{#QaStage}\server\npcs\*"; DestDir: "{app}\server\npcs"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs
Source: "{#QaStage}\server\recipes\*"; DestDir: "{app}\server\recipes"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs
Source: "{#QaStage}\server\data\*"; DestDir: "{app}\server\data"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs
Source: "{#QaStage}\dist\*"; DestDir: "{app}\dist"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "private-qa-installed.txt"; DestDir: "{app}"; Flags: ignoreversion uninsneveruninstall

[Dirs]
Name: "{app}\client\Miropia\Openworld-NVGT-Port"; Flags: uninsneveruninstall
Name: "{app}\server\players"; Flags: uninsneveruninstall
Name: "{app}\server\logs"; Flags: uninsneveruninstall

[Icons]
Name: "{autoprograms}\Openworld NVGT Private QA"; Filename: "{app}\client\main.exe"; WorkingDir: "{app}\client"

[Run]
Filename: "{app}\client\main.exe"; Description: "Play the private QA build"; WorkingDir: "{app}\client"; Flags: nowait postinstall skipifsilent

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var Existing: TFindRec;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\private-qa-installed.txt')) then exit;
  if FindFirst(ExpandConstant('{app}\*'), Existing) then begin
    try
      repeat
        if (Existing.Name <> '.') and (Existing.Name <> '..') then begin
          Result := 'Choose a fresh directory. This private QA installer will not overwrite another world.';
          exit;
        end;
      until not FindNext(Existing);
    finally
      FindClose(Existing);
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var Command: String;
    Code: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  if FileExists(ExpandConstant('{app}\datakey.txt')) then exit;
  { No key is shipped or displayed. This creates a fresh local key without
    replacing an existing one. Move within the directory commits it atomically. }
  Command := '-NoLogo -NoProfile -NonInteractive -Command "' +
    '$ErrorActionPreference=''Stop'';$root=(Get-Location).Path;' +
    '$key=[IO.Path]::Combine($root,''datakey.txt'');$tmp=[IO.Path]::Combine($root,[Guid]::NewGuid().ToString(''N'')+''.tmp'');' +
    '$rng=[Security.Cryptography.RandomNumberGenerator]::Create();try{$bytes=New-Object byte[] 32;$rng.GetBytes($bytes);' +
    '[IO.File]::WriteAllText($tmp,[BitConverter]::ToString($bytes).Replace(''-'',''''));[IO.File]::Move($tmp,$key);' +
    '}finally{$rng.Dispose();if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}}"';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Command,
    ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    RaiseException('The private local data key could not be created. No existing key was replaced.');
end;
