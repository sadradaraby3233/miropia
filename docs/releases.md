# Miropia releases

This game's source and installer are private. Download the Windows x64 setup
from this repository's Releases page while signed in to GitHub. The installer
runs per user without administrator rights. If you already have a portable
copy and want to keep playing from that folder, back it up and choose the same
folder in setup. Alternatively, copy your own `settings.json`, `settings.key`,
and `server/players/` to the new installation. Do not share these files.

## Updates on Windows

1. Install the official [GitHub CLI for Windows](https://cli.github.com/) and
   run `gh auth login` in a terminal. Sign in with an account that can read
   this private repository. Do not paste a token into the game.
2. In Miropia's main menu, choose **Updates**. Choose to check now, or turn
   on automatic updates. This choice is off by default.
3. Automatic updates check and download in the background once when the game
   starts. When ready, the installer runs on normal exit. You can cancel a
   staged update or turn automatic updates off from the same menu. You can
   still play if there is no internet connection or GitHub sign-in is missing.

The client accepts newer stable versions only. It checks the installer size
and SHA-256 against the GitHub release metadata, and checks the same bytes
again before starting it. The game never receives your GitHub credential.
An installer is not Authenticode-signed unless a publisher certificate has
been configured separately. The installer does not include or delete saved
accounts, settings, keys or logs. As with regular setup, shut other running
copies of the game before installing.

## Maintainers

Push an annotated `vMAJOR.MINOR.PATCH` tag from a tested commit already on
`main`. The release workflow runs the console tests, publishes a self-contained
Windows x64 client and checks that the installer keeps existing local state.
Only after those checks does the workflow publish the installer and checksum
to the private repository. A branch run started from Actions produces a
non-release smoke installer (version `0.0.0`) without publishing it. The normal
`build.sh` still supports Linux; it does not use the Windows updater.

The byte check trusts GitHub's authenticated release channel, not arbitrary
URLs or checksums in release notes. Keep release write access restricted.
