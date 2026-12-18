param([Parameter(Mandatory=$true)][string]$Setup)
$ErrorActionPreference = 'Stop'
$setup = (Resolve-Path -LiteralPath $Setup).Path
$target = Join-Path ([IO.Path]::GetTempPath()) ('miropia-install-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$target/server/players" -Force | Out-Null
Set-Content -LiteralPath "$target/settings.key" -Value 'settings sentinel'
Set-Content -LiteralPath "$target/server/players/saved-player" -Value 'player sentinel'
$install = Start-Process $setup -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=`"$target`"") -Wait -PassThru
if ($install.ExitCode -ne 0) { throw 'Miropia installer failed.' }
foreach ($file in @('OpenWorld.Client.exe','SDL2.dll','README-SDL.txt','LICENSE-SDL.txt','OpenAL32.dll','README-OPENAL.txt','LICENSE-OPENAL.txt','LICENSE','LICENSE-SOUNDS','THIRD-PARTY','server/map/starting.map','sounds')) {
  if (!(Test-Path -LiteralPath "$target/$file")) { throw "Installer omitted $file." }
}
foreach ($relative in @('sdl2/SDL2.dll','openal-soft/OpenAL32.dll')) {
    $vendorDll = Join-Path $PSScriptRoot "../third_party/$relative"
    $dll = Split-Path $vendorDll -Leaf
    if ((Get-FileHash -LiteralPath "$target/$dll" -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $vendorDll -Algorithm SHA256).Hash) {
        throw "Installed DLL does not match the vendored Windows x64 DLL: $dll"
    }
}
if ((Get-Content -LiteralPath "$target/settings.key") -ne 'settings sentinel' -or (Get-Content -LiteralPath "$target/server/players/saved-player") -ne 'player sentinel') { throw 'Installer touched user state.' }
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class MiropiaSmokeWin32 {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
}
'@
$trace = Join-Path $target 'miropia-sdl-startup.trace'
$env:MIROPIA_QA_WINDOW_TRACE = $trace
$env:ALSOFT_DRIVERS = 'null' # Exercise the actual OpenAL DLL without depending on hosted sound hardware.
$player = Start-Process -FilePath "$target/OpenWorld.Client.exe" -WorkingDirectory $target -PassThru
try {
  $window = [IntPtr]::Zero
  for ($i=0; $i -lt 120; $i++) {
    Start-Sleep -Milliseconds 250
    $player.Refresh()
    if ($player.HasExited) { throw 'SDL game exited before opening its window.' }
    if (!(Test-Path -LiteralPath $trace) -or ('title-ready' -notin (Get-Content -LiteralPath $trace))) { continue }
    $candidate = $player.MainWindowHandle
    if ($candidate -eq [IntPtr]::Zero) { continue }
    $class = [Text.StringBuilder]::new(256)
    [void][MiropiaSmokeWin32]::GetClassName($candidate, $class, $class.Capacity)
    if ($class.ToString() -eq 'SDL_app') { $window = $candidate; break }
  }
  if ($window -eq [IntPtr]::Zero) { throw 'The installed game did not reach its title menu in an SDL window.' }
  if ('audio-backend=openal' -notin (Get-Content -LiteralPath $trace)) { throw 'The bundled OpenAL backend was not selected.' }
  if ('no-console-attached' -notin (Get-Content -LiteralPath $trace)) { throw 'The installed game attached a console.' }
  if (![MiropiaSmokeWin32]::PostMessage($window, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)) { throw 'Windows rejected posting WM_CLOSE.' }
  if (!$player.WaitForExit(10000)) { throw 'The SDL game did not exit after Windows accepted WM_CLOSE.' }
  if ('window-close-handled' -notin (Get-Content -LiteralPath $trace)) { throw 'The SDL game shut down without confirming window-close handling.' }
  if ($player.ExitCode -ne 0) { throw 'The SDL game exited with an error.' }
} finally {
  if (Test-Path -LiteralPath $trace) { Get-Content -LiteralPath $trace }
  if (!$player.HasExited) { Stop-Process -Id $player.Id -Force }
  Remove-Item Env:MIROPIA_QA_WINDOW_TRACE,Env:ALSOFT_DRIVERS
}
