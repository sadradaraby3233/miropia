# Vendored SDL2 2.32.10

Source: [the official SDL2 2.32.10 release](https://github.com/libsdl-org/SDL/releases/tag/release-2.32.10). SDL2 is
licensed under the zlib license. See `LICENSE-SDL.txt` (copied from the source).
The source tarball is unchanged. `SDL2.dll` and `README-SDL.txt` are unmodified
from the official `SDL2-2.32.10-win32-x64.zip` package. That ZIP is not stored twice in this repo.

| Upstream asset | Published SHA-256 |
|---|---|
| `SDL2-2.32.10.tar.gz` | `5f5993c530f084535c65a6879e9b26ad441169b3e25d789d83287040a9ca5165` |
| `SDL2-2.32.10-win32-x64.zip` | `6cf9706eefd0a4a06dc764007934d428afaf029fabdd408a9e646048c91e18fb` |

Windows x64 builds copy this DLL beside the executable. The Windows installer
ships the DLL and both vendor notices. The release's matching Miropia source
archive includes this directory and the SDL source tarball. Other platforms
retain their existing SDL path. No SDL download is required for Windows x64
once this repository is cloned; other build dependencies are separate.

To update, choose one official SDL release, verify its asset digests, replace
this directory's SDL files and checksums together, and rerun Windows installer
and launch tests. Use `sha256sum -c SHA256SUMS.txt` from this directory to
verify the vendored files.
