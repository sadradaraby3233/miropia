# Miropia NVGT Android QA preview

This is a debug test build, not an update to the C# Android app. A successful
Android QA workflow on public main keeps a downloadable Actions artifact.
That is not a stable release. Do not
install it over another app or use a real Miropia account. It uses application ID
`qa.miropia.nvgt.preview3`, keeps a separate local world and does not import
existing accounts, worlds, settings or signing keys. This repaired test app can
be installed alongside the earlier QA app; uninstalling is not required. On
a fresh installation it creates its local data key automatically and uses
default settings until you change them. The preview asks Android
not to back up its app data. Do not use it to store real accounts; that setting
is not Keystore and does not prove retention or transfer behavior on a device. Creating a new debug APK
with the local builder gives it a new temporary signing key. Do not use it as an
update for an earlier debug APK.

Build on Linux with the pinned December 15 NVGT toolchain, JDK 17 and Android
build tools 36.0.0, with SDK platform 36 installed. The builder verifies the APK
signature and every stock file. It never chooses a device or installs the app:

```sh
python3 tools/build-android-private.py --nvgt "$NVGT_ROOT/nvgt" \
  --sdk "$ANDROID_HOME" --java "$JAVA_HOME" \
  --output /tmp/Openworld-NVGT-Private.apk
```

The pinned engine packages ARM64 only and requires Android API 28 or later.
Use a separate ARM64 test device or compatible test emulator. Do not replace a
user's current install. APK validation and desktop synthetic gestures do not
prove the Android app starts, plays audio or supports TalkBack. The preview
speaks its own interface; TalkBack detection and coexistence are not verified.

## Stock world updates

The preview records which stock files shipped with the package. On the next
launch after an update, it replaces a file only if the old bytes still match
that record. It leaves custom files, authoring backups, accounts and the data
key alone. If a previous preview lacks the record, its existing files are left
in place. Newly shipped files can still be added. The stock-update fixture
covers an interrupted rename and retry. Installing an update on a device is a
separate check. Prepare a private, same-signer pair in one build:

```sh
python3 tools/build-android-private.py --nvgt "$NVGT_ROOT/nvgt" \
  --sdk "$ANDROID_HOME" --java "$JAVA_HOME" \
  --output /tmp/Openworld-Retention-1.apk \
  --upgrade-output /tmp/Openworld-Retention-2.apk
```

Both APKs use `qa.miropia.nvgt.retention`, a separate profile from the regular
preview and the live app. They share one temporary signing certificate, and
version 2 adds an audible stock message when you enter the local world. Use
both files from the same build. On an approved disposable device where the
retention profile is not installed:

1. Install version 1. Create a disposable local account, walk to a known tile,
   change a setting, and exit normally.
2. Install version 2 **over the same profile without uninstalling it**. Do not
   uninstall an existing profile to work around a failed signature check.
3. Sign in to the same test account. Check that the position and setting are
   unchanged and the new stock message is spoken. If testing an authored
   world, verify its edited map remains in place.

The build does not connect to a device, install anything, or retain the signing
key. Rebuilding a pair yields a new signer, not an update for an earlier pair.

## Planned touch checks on the private build

- Menus: one finger up or down to move, left or right for the first or last
  option, tap to repeat, double-tap to select. Two fingers up/down change music.
- World: one finger swipes to move. Two fingers turn or jump; down holds duck
  until a finger lifts. On a bicycle, one finger swipes up to pedal or down to
  brake; steer left/right with two fingers.
- Tap the middle to use, double-tap to pick up, two-finger tap for the bag, or
  hold and lift for Actions. Top left/right/center announces hands. Three
  fingers tap to go back. Inventory has its own navigation and hand gestures.
- The edit keyboard occupies the bottom half. Slide over a key to explore
  and lift over a key to type it. Lift outside to cancel. Ordinary fields
  speak accepted characters, and password fields say Star for each accepted
  character without speaking its key preview. The bottom row has Symbols,
  Shift, Space, At, Minus, Dot and Enter. Backspace is directly above Enter.
- With an edit box focused, one-finger left/right in the upper half goes to
  Home/End. Two fingers move by character and three by word. Move the fingers
  together, then lift. One finger up/down in the upper half changes fields.
  These are app gestures; if Android routes a gesture to TalkBack instead,
  the app does not receive it. Verify gesture delivery on a TalkBack device.

Before any distribution, verify real sound and speech, touch gestures and
focus loss, offline create/sign in, saved world reopen, retention across an
approved update, secure Android Keystore records and the current authenticated
online endpoint. Never use the debug build as a replacement for the current
Android app or for a production server.
