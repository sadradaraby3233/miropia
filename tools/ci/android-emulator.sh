#!/usr/bin/env bash
set -euo pipefail
apk=${1:?Pass the verified x86-64 APK}
system_image='system-images;android-34;google_apis;x86_64'
test -c /dev/kvm || { echo 'KVM is unavailable on this runner.' >&2; exit 1; }
sudo setfacl -m "u:$USER:rw" /dev/kvm
sdkmanager 'emulator' "$system_image"
export ANDROID_USER_HOME="${RUNNER_TEMP:-/tmp}/miropia-android-user"
export ANDROID_AVD_HOME="$ANDROID_USER_HOME/avd"
unset ANDROID_SDK_HOME
mkdir -p "$ANDROID_AVD_HOME"
avd_dir="$ANDROID_AVD_HOME/miropia_ci.avd"
printf 'no\n' | avdmanager create avd --force --name miropia_ci --path "$avd_dir" --package "$system_image" --device 'pixel_4'
test -f "$avd_dir/config.ini" || { echo 'avdmanager did not write the emulator config at the chosen path.' >&2; exit 1; }
# Some SDK tools consult ANDROID_USER_HOME while the emulator consults
# ANDROID_AVD_HOME. Put the pointer in the latter explicitly if needed.
if [[ ! -f "$ANDROID_AVD_HOME/miropia_ci.ini" ]]; then
  printf 'avd.ini.encoding=UTF-8\npath=%s\ntarget=android-34\n' "$avd_dir" > "$ANDROID_AVD_HOME/miropia_ci.ini"
fi
"$ANDROID_HOME/emulator/emulator" -list-avds | grep -Fx 'miropia_ci'
export PATH="$ANDROID_HOME/platform-tools:$PATH"
export ANDROID_SERIAL=emulator-5554
emulator_log="${RUNNER_TEMP:-/tmp}/miropia-ci-emulator.log"
"$ANDROID_HOME/emulator/emulator" -avd miropia_ci -port 5554 -no-window -no-snapshot -no-audio \
  -no-boot-anim -gpu swiftshader_indirect -accel on > "$emulator_log" 2>&1 &
emulator_pid=$!
cleanup() {
  result=$?
  if [[ "$result" != 0 ]]; then tail -50 "$emulator_log" >&2; fi
  timeout 6 adb emu kill || { if kill -0 "$emulator_pid" 2>/dev/null; then kill "$emulator_pid"; fi; }
  wait "$emulator_pid" || true
}
trap cleanup EXIT
for _ in {1..60}; do
  kill -0 "$emulator_pid"
  if timeout 3 adb get-state 2>/dev/null | grep -Fxq device; then break; fi
  sleep 2
done
ready=0
for _ in {1..75}; do
  if [[ "$(timeout 3 adb shell getprop sys.boot_completed | tr -d '\r')" == 1 ]]; then ready=1; break; fi
  kill -0 "$emulator_pid"
  sleep 2
done
[[ "$ready" == 1 ]]
adb shell input keyevent KEYCODE_WAKEUP
adb shell wm dismiss-keyguard
timeout 60 adb install "$apk"
python3 tools/ci/android-offline-smoke.py
printf '%s\n' 'Verified Android 14 emulator install, native menu, and opening Offline account. In-world gesture and save cases run in the game-session suite above; physical touch and TalkBack are not covered.' >> "$GITHUB_STEP_SUMMARY"
