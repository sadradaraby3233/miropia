param(
    [Parameter(Mandatory=$true)][string]$Stage,
    [Parameter(Mandatory=$true)][string]$Scratch,
    [Parameter(Mandatory=$true)][string]$Project
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$asset = Join-Path $Scratch 'innosetup-6.4.3.exe'
$inno = Join-Path $Scratch 'inno'
$out = Join-Path $Scratch 'installer-output'
$target = Join-Path $Scratch 'installed-world'
$null = New-Item -ItemType Directory -Path $out, $target
Invoke-WebRequest -Uri 'https://github.com/jrsoftware/issrc/releases/download/is-6_4_3/innosetup-6.4.3.exe' -OutFile $asset
$expected = 'f3c42116542c4cc57263c5ba6c4feabfc49fe771f2f98a79d2f7628b8762723b'
if ((Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash -ine $expected) { throw 'Unexpected Inno Setup package.' }
$install = Start-Process $asset -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR="' + $inno + '"')) -Wait -PassThru
if ($install.ExitCode -ne 0) { throw 'Could not install the pinned Inno Setup compiler.' }
& (Join-Path $inno 'ISCC.exe') "/DQaStage=$Stage" "/DQaOut=$out" (Join-Path $Project 'installer/private-windows-qa.iss') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the private QA installer.' }
$setup = Join-Path $out 'Openworld-NVGT-Private-QA-Setup-win-x64.exe'

function Invoke-QaSetup([string] $Destination) {
    Start-Process $setup -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/TASKS=',('/DIR="' + $Destination + '"')) -Wait -PassThru
}
$foreign = Join-Path $Scratch 'foreign-world'
$null = New-Item -ItemType Directory -Path $foreign
Set-Content -LiteralPath "$foreign/foreign-world.txt" 'Do not replace'
$refuse = Invoke-QaSetup $foreign
if ($refuse.ExitCode -eq 0 -or (Test-Path -LiteralPath "$foreign/client/main.exe") -or
    ((Get-Content -LiteralPath "$foreign/foreign-world.txt") -ne 'Do not replace')) { throw 'Installer did not protect an unrelated folder.' }

$first = Invoke-QaSetup $target
if ($first.ExitCode -ne 0) { throw "Private QA fresh install exited $($first.ExitCode)." }
foreach ($relative in @('client/main.exe','server/server.exe','server/map/starting.map','server/players','dist/readme.txt','private-qa-installed.txt','datakey.txt')) {
    if (!(Test-Path -LiteralPath "$target/$relative")) { throw "Installed QA build omitted $relative." }
}
foreach ($relative in @('client/main.exe','server/server.exe','server/map/starting.map')) {
    if ((Get-FileHash -LiteralPath "$Stage/$relative").Hash -ne (Get-FileHash -LiteralPath "$target/$relative").Hash) { throw "Installed payload mismatch: $relative." }
}
$keyPath = Join-Path $target 'datakey.txt'
$keyHash = (Get-FileHash -LiteralPath $keyPath).Hash
if ((Get-Item -LiteralPath $keyPath).Length -ne 64) { throw 'Installer did not generate a fresh data key.' }
$playerFixture = Join-Path $target 'server/players/ci-retention.txt'
Set-Content -LiteralPath $playerFixture 'CI player retention fixture'
$settingsFixture = Join-Path $target 'client/Miropia/Openworld-NVGT-Port/ci-retention.txt'
Set-Content -LiteralPath $settingsFixture 'CI settings retention fixture'
$mapPath = Join-Path $target 'server/map/starting.map'
Add-Content -LiteralPath $mapPath "`n# QA retention fixture"
$mapHash = (Get-FileHash -LiteralPath $mapPath).Hash
$again = Invoke-QaSetup $target
if ($again.ExitCode -ne 0) { throw "Private QA reinstall exited $($again.ExitCode)." }
if ((Get-FileHash -LiteralPath $keyPath).Hash -ne $keyHash -or (Get-FileHash -LiteralPath $mapPath).Hash -ne $mapHash -or
    !(Test-Path -LiteralPath $playerFixture) -or !(Test-Path -LiteralPath $settingsFixture)) { throw 'QA reinstall changed local state.' }
Write-Host 'Private installer rejected a foreign folder, staged the expected native executables, generated a per-install key, and preserved local state on reinstall.'
[PSCustomObject]@{Setup=$setup; App=$target; Key=$keyPath; KeyHash=$keyHash; Map=$mapPath; MapHash=$mapHash; Player=$playerFixture; Settings=$settingsFixture}
