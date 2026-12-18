param([Parameter(Mandatory=$true)][string]$Version)
$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$') { throw 'A stable three-part version is required.' }
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
if (Test-Path release-stage) { throw 'Remove or move the old release-stage directory first.' }
$stage = New-Item -ItemType Directory -Path release-stage
& dotnet publish src/OpenWorld.Client/OpenWorld.Client.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None `
    -p:ContinuousIntegrationBuild=true "-p:Version=$Version" -o $stage.FullName
if ($LASTEXITCODE -ne 0) { throw 'Windows client publish failed.' }
$exe = Join-Path $stage.FullName 'OpenWorld.Client.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Windows client executable is missing.' }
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
Copy-Item -LiteralPath dist/readme.txt,dist/changelog.txt -Destination $stage.FullName
Set-Content -LiteralPath (Join-Path $stage.FullName 'kaboomba-installed.txt') -Value 'kaboomba-release-installer-v1' -Encoding ascii
$private = Get-ChildItem -LiteralPath $stage.FullName -Recurse -Force | Where-Object {
    $_.Name -match '^(players|logs|admins\.txt|datakey\.txt|settings\..*|\.env.*)$' -or
    $_.Extension -match '^\.(key|pfx|pem|snk)$'
}
if ($private) { throw 'Private or local state appeared in the staged installer.' }
