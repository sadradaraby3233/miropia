#!/usr/bin/env bash
# Compile-check a script when only nvgtw is available.
#
# nvgtw is the windowed NVGT build. It has no console, so a compile error opens
# a modal dialog and blocks forever instead of printing. This runs the compile
# with a timeout, kills any dialog left behind, and reports success by whether
# the build artefact appeared.
#
# Needed because Windows Defender quarantined nvgt.exe as a false positive.
set -u
script="$1"
dir="$(dirname "$script")"
base="$(basename "$script" .nvgt)"
rm -f "$dir/$base.zip"
timeout 45 /c/nvgt/nvgtw.exe -c "$script" >/dev/null 2>&1
powershell.exe -NoProfile -Command "Get-Process nvgtw -ErrorAction SilentlyContinue | Stop-Process -Force" >/dev/null 2>&1
if [ -f "$dir/$base.zip" ]; then
	rm -f "$dir/$base.zip"
	echo "COMPILES  $script"
	exit 0
fi
echo "FAILED    $script"
exit 1
