# Make Windows keep a crash dump when NVGT dies natively.
#
# A native crash (heap corruption, access violation) kills the process before
# any script can write crash.txt. With this set, Windows writes a full dump of
# the process into client/dumps/ instead, which says which module and which
# thread died. Run once, from a PowerShell started as administrator:
#
#     powershell -ExecutionPolicy Bypass -File tools\enable_crash_dumps.ps1
#
# Undo with -Remove. Dumps are gitignored; they are large and personal.
param([switch]$Remove)

$base = 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps'
$dumpDir = Join-Path (Split-Path $PSScriptRoot -Parent) 'client\dumps'

foreach ($exe in 'nvgtw.exe', 'nvgt.exe') {
    $key = Join-Path $base $exe
    if ($Remove) {
        if (Test-Path $key) { Remove-Item $key -Recurse -Force }
        continue
    }
    New-Item -Path $key -Force | Out-Null
    Set-ItemProperty -Path $key -Name DumpFolder -Value $dumpDir -Type ExpandString
    Set-ItemProperty -Path $key -Name DumpType -Value 2 -Type DWord      # 2 = full dump
    Set-ItemProperty -Path $key -Name DumpCount -Value 5 -Type DWord
}
if ($Remove) { "crash dumps disabled"; exit 0 }
New-Item -ItemType Directory -Force $dumpDir | Out-Null
"crash dumps enabled. The next crash writes a .dmp into $dumpDir"
