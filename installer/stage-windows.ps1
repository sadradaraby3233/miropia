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
function Test-BundledAudio([string]$Vendor, [string]$Source, [string[]]$RuntimeFiles) {
    $vendorDir = Join-Path $root "third_party/$Vendor"
    $expected = @($Source) + $RuntimeFiles
    $found = @()
    foreach ($line in (Get-Content -LiteralPath "$vendorDir/SHA256SUMS.txt")) {
        if ($line -cnotmatch '^([a-f0-9]{64})  ([A-Za-z0-9.-]+)$') { throw 'Invalid vendor checksum line.' }
        $digest = $Matches[1]; $file = $Matches[2]
        if ($file -cnotin $expected -or $file -cin $found) { throw 'Unexpected or duplicate vendor file.' }
        $found += $file
        if ((Get-FileHash -LiteralPath "$vendorDir/$file" -Algorithm SHA256).Hash -ne $digest) { throw "Vendor checksum mismatch: $file" }
        if ($file -cin $RuntimeFiles -and (Get-FileHash -LiteralPath (Join-Path $stage.FullName $file) -Algorithm SHA256).Hash -ne $digest) {
            throw "Windows publish did not stage the vendored file: $file"
        }
    }
    if ($found.Count -ne $expected.Count) { throw 'Vendor checksum list is incomplete.' }
}
Test-BundledAudio 'sdl2' 'SDL2-2.32.10.tar.gz' @('SDL2.dll','README-SDL.txt','LICENSE-SDL.txt')
Test-BundledAudio 'openal-soft' 'openal-soft-1.25.2.tar.gz' @('OpenAL32.dll','README-OPENAL.txt','LICENSE-OPENAL.txt')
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
