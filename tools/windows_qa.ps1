$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('nvgt-qa-' + [Guid]::NewGuid())
$null = New-Item -ItemType Directory $temp
$installer = Join-Path $temp 'nvgt-install.exe'
$runtime = Join-Path $temp 'engine'
$qa = Join-Path $temp 'game'
$expected = 'e34616232e537ba200976a96267f4b9da9aa9794efbf4b8b09cc2f965e97f1d5'
$endpoint = 'https://github.com/samtupy/nvgt/releases/download/latest/nvgt_0.90.0_dev.exe'
$clientProcess = $null
$serverProcess = $null
$installedQa = $null
$sourceKey = Join-Path $root 'datakey.txt'

function Assert-Exit([string] $Operation) {
    if ($LASTEXITCODE -ne 0) { throw "$Operation exited $LASTEXITCODE" }
}
function Write-LocalKey([string] $Path) {
    $bytes = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
    [IO.File]::WriteAllText($Path, [Convert]::ToHexString($bytes))
}
function Find-GameWindow($Process) {
    for ($i = 0; $i -lt 75; $i++) {
        $Process.Refresh()
        if ($Process.HasExited) { throw 'Packaged client exited before creating its window.' }
        if ($Process.MainWindowHandle -ne [IntPtr]::Zero) { return }
        Start-Sleep -Milliseconds 200
    }
    throw 'Packaged client did not create a window.'
}
function Read-NvgtDiagnostic([IntPtr] $Handle) {
    $parts = @()
    try {
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $window = [Windows.Automation.AutomationElement]::FromHandle($Handle)
        $controls = $window.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
        foreach ($element in $controls) {
            if ($element.Current.Name) { $parts += $element.Current.Name }
            $value = $null
            if ($element.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref]$value)) { $parts += $value.Current.Value }
        }
    } catch { Write-Warning ('Could not read diagnostic dialog: ' + $_) }
    return $parts -join "`n"
}


try {
    Set-Location $root
    if ((Test-Path $sourceKey) -or (Test-Path 'packkey.txt')) { throw 'QA requires a fresh checkout without key files.' }
    Invoke-WebRequest $endpoint -OutFile $installer
    if ((Get-FileHash $installer -Algorithm SHA256).Hash -ine $expected) { throw 'NVGT installer SHA256 changed.' }
    $install = Start-Process $installer -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/TASKS=','/COMPONENTS=core,includes,stubs,stubs\windows',('/DIR="' + $runtime + '"')) -Wait -PassThru
    if ($install.ExitCode -ne 0) { throw "NVGT install exited $($install.ExitCode)" }
    $nvgt = Join-Path $runtime 'nvgt.exe'
    & $nvgt -V
    Assert-Exit 'NVGT version'
    foreach ($entry in @(@('client/main.nvgt', 'client/main.zip'), @('server/server.nvgt', 'server/server.zip'))) {
        & $nvgt -c -p windows $entry[0]
        Assert-Exit "Compile $($entry[0])"
        Expand-Archive $entry[1] (Join-Path $qa ($entry[1].Split('/')[0]))
    }
    Copy-Item client/sounds (Join-Path $qa 'client/sounds') -Recurse
    foreach ($sub in @('items','map','npcs','recipes','data')) { Copy-Item (Join-Path 'server' $sub) (Join-Path $qa 'server') -Recurse }
    Copy-Item 'server/motd.txt' (Join-Path $qa 'server')
    $null = New-Item -ItemType Directory (Join-Path $qa 'server/players'), (Join-Path $qa 'server/logs'), (Join-Path $qa 'dist')
    Copy-Item @('dist/readme.txt','dist/changelog.txt') (Join-Path $qa 'dist')
    $invalid = Get-ChildItem $qa -File -Recurse | Where-Object Name -Match '(?i)(^datakey\.txt$|^packkey\.txt$|^admins\.txt$|\.plinfo$|^settings\.|^help-desk\.dat|^developer-policy\.json|^activities-last-good\.json|\.editor-(tmp|bak)$|\.builder-(tmp|bak)$|\.log$)'
    if ($invalid) { throw 'Historical or generated runtime data entered the package.' }
    Copy-Item 'tools/windows-qa-readme.txt' (Join-Path $qa 'START-HERE.txt')
    Set-Content -LiteralPath (Join-Path $qa 'private-qa-transport.txt') -Value 'This private test package listens only on this machine.'
    if ($env:GITHUB_ACTIONS -eq 'true') {
        $packageDir = Join-Path $root 'build/private-qa'
        $null = New-Item -ItemType Directory -Force $packageDir
        Compress-Archive (Join-Path $qa '*') (Join-Path $packageDir 'Openworld-NVGT-Windows-QA.zip') -Force
    }
    Write-Host 'Windows package staged without keys, admins, saves, or logs, before adding the QA-only audio or state.'
    # Install from the pre-key staging tree. The installer creates its own key.
    $installedQa = & (Join-Path $root 'tools/private-windows-installer.ps1') -Stage $qa -Scratch $temp -Project $root
    $qa = $installedQa.App
    # The following key is for source-based smoke tests only.
    Write-LocalKey $sourceKey
    $serverProcess = Start-Process (Join-Path $qa 'server/server.exe') -WorkingDirectory (Join-Path $qa 'server') -PassThru
    $port = $null
    for ($i = 0; $i -lt 50; $i++) {
        $serverProcess.Refresh()
        if ($serverProcess.HasExited) { throw 'Packaged server exited before binding.' }
        $port = Get-NetUDPEndpoint -OwningProcess $serverProcess.Id -LocalPort 37337 -ErrorAction SilentlyContinue
        if ($port) { break }
        Start-Sleep -Milliseconds 200
    }
    if (!$port) { throw 'Packaged server did not bind UDP 37337.' }
    if ($port | Where-Object { $_.LocalAddress -notin @('127.0.0.1','::1') }) { throw 'Packaged private server bound an external address.' }
    Write-Host 'Packaged Windows server listening only on loopback UDP 37337.'
    $nativeExe = Join-Path $qa 'client/main.exe'
    $audioInclude = Join-Path $root 'tools/qa_audio.nvgt'
    $testAudio = @()
    $clientProcess = Start-Process $nativeExe -WorkingDirectory (Join-Path $qa 'client') -PassThru
    Find-GameWindow $clientProcess
    if ($clientProcess.MainWindowTitle -ne 'openworld') {
        $diagnostic = Read-NvgtDiagnostic $clientProcess.MainWindowHandle
        Write-Host $diagnostic
        if ($diagnostic -notmatch 'failed to initialize sound engine device') { throw "Unexpected Windows client window: $($clientProcess.MainWindowTitle)" }
        Write-Warning 'No physical playback device is available. Continuing with a separate software-audio QA binary, not release audio verification.'
        Stop-Process -Id $clientProcess.Id -Force
        $clientProcess.WaitForExit()
        Move-Item $nativeExe (Join-Path $temp 'native-client-original.exe')
        Remove-Item 'client/main.zip'
        $testAudio = @('-i', $audioInclude)
        & $nvgt @testAudio -c -p windows 'client/main.nvgt'
        Assert-Exit 'Compile software-audio QA client'
        Expand-Archive 'client/main.zip' (Join-Path $qa 'client') -Force
        $clientProcess = Start-Process $nativeExe -WorkingDirectory (Join-Path $qa 'client') -PassThru
        Find-GameWindow $clientProcess
        if ($clientProcess.MainWindowTitle -ne 'openworld') {
            Write-Host (Read-NvgtDiagnostic $clientProcess.MainWindowHandle)
            throw "Software-audio client window did not open: $($clientProcess.MainWindowTitle)"
        }
    }
    Write-Host 'Packaged Windows client opened its own openworld window.'
    $shell = New-Object -ComObject WScript.Shell
    if ($shell.AppActivate($clientProcess.Id)) { Write-Host 'Windows reported the client window could be activated.' }
    else { Write-Warning 'Runner did not grant foreground activation; verify on an interactive Windows desktop.' }
    $closeAccepted = $clientProcess.CloseMainWindow()
    $closedNatively = $closeAccepted -and $clientProcess.WaitForExit(3500)
    if (!$closedNatively) {
        $clientProcess.Refresh()
        Write-Warning 'WINDOW_CLOSE_UNHANDLED: the pinned NVGT engine did not exit when Windows requested title-bar close.'
        if (!$shell.AppActivate($clientProcess.Id)) { throw 'Could not activate the NVGT window to test its keyboard exit.' }
        Start-Sleep -Milliseconds 400
        $shell.SendKeys('{ESC}')
        if (!$clientProcess.WaitForExit(8000)) { throw 'Packaged client did not exit via the keyboard from the main menu.' }
    }
    if ($clientProcess.ExitCode -ne 0) { throw "Packaged client exit code: $($clientProcess.ExitCode)" }
    if ($closedNatively) { Write-Host 'Packaged Windows client handled the window close and exited normally.' }
    else { Write-Host 'Packaged Windows client handled the keyboard menu exit and exited normally.' }
    if (!$serverProcess.HasExited) { Stop-Process -Id $serverProcess.Id -Force; $serverProcess.WaitForExit() }
    $uninstall = Start-Process (Join-Path $qa 'unins000.exe') -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -Wait -PassThru
    if ($uninstall.ExitCode -ne 0 -or (Test-Path -LiteralPath $nativeExe) -or (Test-Path -LiteralPath "$qa/server/server.exe")) { throw 'Private QA uninstall did not remove both executables.' }
    if ((Get-FileHash -LiteralPath $installedQa.Key).Hash -ne $installedQa.KeyHash -or
        (Get-FileHash -LiteralPath $installedQa.Map).Hash -ne $installedQa.MapHash -or
        !(Test-Path -LiteralPath $installedQa.Player) -or !(Test-Path -LiteralPath $installedQa.Settings)) { throw 'Private QA uninstall changed local state.' }
    Write-Host 'Private QA uninstall removed both executables and preserved key, map, settings and player files.'
    if ($env:GITHUB_ACTIONS -eq 'true') {
        Copy-Item -LiteralPath $installedQa.Setup -Destination $packageDir
    }
    foreach ($case in @('smoke_online','smoke_eastgate','smoke_animals','smoke_pets','smoke_pet_fetch','smoke_pet_water','smoke_hands_save','smoke_ranks','smoke_policy','smoke_policy_systems','smoke_builder','smoke_content','smoke_authored','smoke_tickets','smoke_activities','smoke_workshop','smoke_courier','smoke_helpers','smoke_escort','smoke_npc_care','smoke_degree','smoke_npc_memory','smoke_npc_life','smoke_economy','smoke_work','smoke_cooking_stages','smoke_shops','smoke_weather','smoke_weather_play','smoke_weather_audio','smoke_landmarks','smoke_navigation','smoke_tracking','smoke_camera','smoke_social','smoke_channels_controls','smoke_desktop_keys','smoke_learn_sounds','smoke_inventory_actions','smoke_pm','smoke_output','smoke_settings','smoke_accounts_server','smoke_crafting','smoke_crafting_book','smoke_injury_support','smoke_pharmacy','smoke_survival_parity','smoke_pacing','smoke_air_movement','smoke_walking_contacts','smoke_loose_props','smoke_football','smoke_item_flight','smoke_m3','smoke_objects','smoke_ride','smoke_rider_contacts','smoke_rider_ledges','smoke_bones','smoke_sounds','smoke_fire','smoke_fire_audio','smoke_world_audio_zones','smoke_android_stock','smoke_mobile_gestures','smoke_mobile_keyboard','smoke_personal_audio','smoke_globals')) {
        $results = & $nvgt @testAudio ("tests/$case.nvgt") | Out-String
        Write-Host $results
        Assert-Exit $case
        if ($results -match '(?m)^\s*FAIL\s' -or $results -notmatch '(?m)^ALL PASS\s*$') { throw "$case did not pass." }
    }
} finally {
    foreach ($p in @($clientProcess, $serverProcess)) {
        if ($null -ne $p -and !$p.HasExited) { Stop-Process -Id $p.Id -Force; $p.WaitForExit() }
    }
    Remove-Item $sourceKey -Force -ErrorAction SilentlyContinue
    Remove-Item $temp -Force -Recurse -ErrorAction SilentlyContinue
}
