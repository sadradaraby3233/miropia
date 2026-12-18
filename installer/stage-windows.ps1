param([Parameter(Mandatory=$true)][string]$Version)
$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$') { throw 'A stable three-part version is required.' }
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
if (Test-Path release-stage) { throw 'Remove or move the old release-stage directory first.' }
$stage = New-Item -ItemType Directory -Path release-stage
& dotnet publish src/OpenWorld.Client/OpenWorld.Client.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None `
    -p:MiropiaWindowsWindow=true -p:ContinuousIntegrationBuild=true "-p:Version=$Version" -o $stage.FullName
if ($LASTEXITCODE -ne 0) { throw 'Windows client publish failed.' }
$exe = Join-Path $stage.FullName 'OpenWorld.Client.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Windows client executable is missing.' }
# Windows subsystem 2 is graphical; 3 would open a console at launch.
$pe = [IO.File]::ReadAllBytes($exe)
$header = [BitConverter]::ToInt32($pe, 0x3c)
if ([BitConverter]::ToUInt32($pe, $header) -ne 0x00004550 -or [BitConverter]::ToUInt16($pe, $header + 24 + 68) -ne 2) {
    throw 'Windows client was not built as a no-console executable.'
}
$sdlTemp = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $sdlTemp | Out-Null
try {
    $zip = Join-Path $sdlTemp 'SDL2.zip'
    Invoke-WebRequest -Uri 'https://github.com/libsdl-org/SDL/releases/download/release-2.32.10/SDL2-2.32.10-win32-x64.zip' -OutFile $zip
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne '6cf9706eefd0a4a06dc764007934d428afaf029fabdd408a9e646048c91e18fb') {
        throw 'Unexpected SDL2 download.'
    }
    Expand-Archive -LiteralPath $zip -DestinationPath $sdlTemp
    Copy-Item -LiteralPath (Join-Path $sdlTemp 'SDL2.dll'),(Join-Path $sdlTemp 'README-SDL.txt') -Destination $stage.FullName
} finally { Remove-Item -LiteralPath $sdlTemp -Recurse -Force }
$tracked = & git ls-files -- 'server/map' 'server/items' 'server/npcs' 'server/recipes' 'server/data' 'server/motd.txt' 'client/sounds'
if ($LASTEXITCODE -ne 0 -or !$tracked) { throw 'Cannot list tracked game data.' }
foreach ($file in $tracked) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or ((Get-Item -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'A tracked game file is missing or linked.'
    }
    $relative = $file -creplace '^client/sounds/', 'sounds/'
    $destination = Join-Path $stage.FullName $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $file -Destination $destination
}
Copy-Item -LiteralPath dist/readme.txt,dist/changelog.txt,LICENSE,LICENSE-SOUNDS -Destination $stage.FullName
& "$PSScriptRoot/stage-windows-notices.ps1" -Stage $stage.FullName
Set-Content -LiteralPath (Join-Path $stage.FullName 'kaboomba-installed.txt') -Value 'kaboomba-release-installer-v1' -Encoding ascii
$private = Get-ChildItem -LiteralPath $stage.FullName -Recurse -Force | Where-Object {
    $_.Name -match '^(players|logs|admins\.txt|datakey\.txt|settings\..*|\.env.*)$' -or
    $_.Extension -match '^\.(key|pfx|pem|snk)$'
}
if ($private) { throw 'Private or local state appeared in the staged installer.' }
