# Manual build and play-test workflows

Open **Actions**, pick a workflow and select **Run workflow**. Ordinary source pushes do not start these jobs. The jobs print results to the run log and do not upload installers or APKs, publish releases, or deploy anything.

| Workflow | What it checks |
| --- | --- |
| Miropia Windows build | Creates a Windows x64 installer, installs it in a disposable runner directory, and checks that it preserves existing settings and saves. |
| Miropia Android build | Clean APK build for ARM64 and x86-64, with ZIP, native launcher, signature, and SDK checks. The APK has a temporary QA signature. |
| Miropia Windows play test | Runs game-session checks on Windows, including keyboard bindings, saves, and encrypted two-player sessions against a local server. |
| Miropia Android play test | Runs the shared gameplay suite for gestures, inventory, crafting book and saves, then installs an x86-64 APK in an Android 14 emulator. An injected double-tap must open Offline account in the native UI. |

These are automated checks. The emulator check stops at the account menu; it does not verify movement or the crafting book through native touch. Physical keyboards, phones, TalkBack and audio output still need hands-on play tests. The separate Windows release workflow only stages its installer when dispatched explicitly; tag pushes do not publish a release.
