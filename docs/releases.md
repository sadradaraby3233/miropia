# Miropia releases

Download the Windows x64 setup from the public Miropia repository's Releases page. No GitHub account is needed. The installer
runs per user without administrator rights. If you already have a portable
copy and want to keep playing from that folder, back it up and choose the same
folder in setup. Alternatively, copy your own `settings.json`, `settings.key`,
and `server/players/` to the new installation. Do not share these files.

## Updates on Windows

1. If you're moving from an older private build, install once using the new
   public setup. The old game's update menu still looks at the private channel.
2. In Miropia's main menu, choose **Updates**. Choose to check now, or turn
   on automatic updates. This choice is off by default.
3. Automatic updates check and download in the background once when the game
   starts. When ready, the installer runs on normal exit. You can cancel a
   staged update or turn automatic updates off from the same menu.

The client accepts newer stable versions only. It checks the installer size
and SHA-256 against the GitHub release metadata, and checks the same bytes
again before starting it. The game never receives your GitHub credential.
An installer is not Authenticode-signed unless a publisher certificate has
been configured separately. The installer does not include or delete saved
accounts, settings, keys or logs. As with regular setup, shut other running
copies of the game before installing.

## Maintainers

Run the Windows release-installer workflow manually from the tested commit
on `main`, with the intended three-part version. It checks the game and tests
that installation preserves existing saves and settings. Its installer is a
short-lived Actions artifact. Pushing a tag alone does not publish anything.
Prepare, scan and verify every intended release asset before attaching them to
a draft release. Publish only when that draft is complete and approved.

The updater verifies against GitHub's public release metadata, not arbitrary
URLs or checksums in release notes. Keep release write access restricted.

## Android signing

Stable APKs must match `release/miropia-android-signing-cert.pem`. Its
certificate and fingerprint are public; the signing key is not part of this
repository or GitHub Actions. Compare the certificate fingerprint with
`apksigner verify --print-certs` before publishing an APK. An older test APK
signed with a different key cannot be upgraded in place to this stable APK.
Do not uninstall a test copy without first considering its local saves.
