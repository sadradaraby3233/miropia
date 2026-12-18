# Miropia on Android (in development)

This app hosts the same `GameSession`, maps, account forms, encrypted UDP client and software stereo mixer as the desktop game. Android supplies native controls, text input, text-to-speech and the stereo output device. Offline play hosts the real server in the app and keeps its content and saves in app-private storage. Android keeps its local record keys in Android Keystore under separate keys for offline accounts, tickets, preferences, and each sign-in profile. Android record files are bound to that app install, not desktop passphrase files. Losing the key leaves existing records untouched. Desktop storage and the online wire protocol are unchanged. Online play asks for a host and UDP port; it does not assume a public server exists. Sign-in profiles are separate per server and from offline play.

## Build the development APK

Use the .NET 10 SDK with the `android` workload, Java 17, and Android SDK platform 36 and build tools 36. The desktop solution remains buildable with .NET 8 without Android tooling. Build the Android app directly:

```sh
dotnet build src/OpenWorld.Android/OpenWorld.Android.csproj -c Debug
```

For an x64 emulator-only APK, add `-p:MiropiaAndroidRids=android-x64`. The default packages ARM64 and x64. `-p:AndroidSdkDirectory=...` and `-p:JavaSdkDirectory=...` can specify nonstandard tool locations. A debug signature is for testing. No release signing setup is checked in. Bundled world data excludes live accounts, staff bootstrap lists, logs and server secrets.

## Manual GitHub build

The private repository's **Actions → Miropia Android build → Run workflow** checks a clean QA build for ARM64 and x86-64. Ordinary pushes do not start it. It uses a runner-local debug signature, not the development machine's key, and does not retain an APK artifact, create a release or deploy anything. The run summary records the size and SHA-256. A signature and package check do not prove a device launch.

## Play controls

Miropia speaks its own menus and world. Turn off TalkBack before playing. If TalkBack or touch exploration is active, Miropia asks you to turn it off and does not accept game gestures.

- In menus, swipe up or down to hear the previous or next option. Tap once to hear its name and position. Double-tap to select it. Swipe left to jump to the first option, right for the last.
- Swipe up with two fingers to raise the music volume, down to lower it. Windows uses Page Up and Page Down in the menu. Music volume is saved.
- In an edit field, slide a finger over the on-screen keyboard to hear keys. Lift it over a key to type only that key. Lift outside the keyboard to cancel the touch. Backspace and Enter are on the right; Shift and Space are below the letters. F3 switches keyboard sounds on or off. On Windows without a touch digitizer, press F2 in a text field to open the same keyboard.
- In the world, swipe with one finger to move relative to where you face. With two fingers, swipe up to jump, left or right to turn, or down and hold to duck. Lift a finger to unduck. On the bike, swipe up to pedal, down to brake, and left or right with two fingers to steer.
- Tap the middle to use (Space), double-tap to pick up, tap with two fingers to open inventory, or hold and release with one finger for Actions. Single-tap the top left, top right, or top center to hear your left hand, right hand, or both hands. The visual caption shows the latest announcement.
- In inventory, swipe up/down to browse, swipe left/right to put the focused item in the corresponding hand, or swipe up/down with two fingers to go to the first/last item. Tap to repeat the item; double-tap to close the inventory. To drop a bag item, use Actions → Items and work → Drop something from the bag.

## Before distributing

Use a clean Release rebuild and check the generated APK, not just the compiler exit:

```sh
dotnet build src/OpenWorld.Android/OpenWorld.Android.csproj -t:Rebuild -c Release
python3 tools/verify-android-qa.py src/OpenWorld.Android/bin/Release/net10.0-android/game.miropia.client-Signed.apk
```

The verifier checks ZIP integrity and the static JNI callbacks for both packaged ABIs. For an intentional emulator-only build, pass `--abi x86_64`. Use `apksigner verify` separately. A signed incremental build once omitted the native activity methods while still compiling, and Android could not open it. Passing these checks does not replace an install and launch test.

- Run desktop regression tests. Parse each APK's manifest and verify debug/release signatures and requested ABIs.
- On a clean emulator and a physical ARM64 phone, install, start, create/sign into offline and online accounts, move, interact, save, leave and reopen. For online verification use the real server in a temporary private world; do not assume a public endpoint.
- Verify on an actual device with TalkBack active that the game asks to turn it off and blocks play. With TalkBack off, test every menu and movement gesture, password masking, error recovery, chat and touchscreen edit cancellation.
- Hear actual game audio and speech. The game pauses its output when Android gives audio focus to another app or it moves to the background. Test headphones, game events, ambience, positional panning, calls/other audio, resume, and a missing speech engine. A sound listed in the APK or a build that compiles does not prove that playback worked.
- Check parity in inventory and both hands, crafting, riding, activities, pets, developer tools, map changes, settings, chat/history, save/reload, reconnection, and online/offline failure handling. Keep desktop release and Android APK publication separate.

On the exact build 3 stock offline map, the first offline entry after upgrading places the crafting book in the bedroom and adds categories to unchanged stock recipes. Custom maps, custom recipes and player saves are left alone.
