# Miropia

Miropia is an audio-only life simulation. Explore Eastgate by listening, trade,
craft, care for animals, and build your own places. This branch is the NVGT
port. It is a local-play preview, not an in-place upgrade for the C# releases.

- [Player guide](dist/readme.txt), [controls and developer desk](docs/staff.md)
- [Build and test](CONTRIBUTING.md), [Android QA and upgrade checks](docs/android-private.md)
- [Existing Windows v1.1.0 release](https://github.com/sadradaraby3233/miropia/releases/tag/v1.1.0)

The **Miropia NVGT Android QA build** workflow produces an Actions artifact for
ARM64 devices running Android 9 or newer. It installs as a separate test app.
Create a disposable local account. It does not use existing accounts, worlds,
production signing keys or the stable update channel. Device launch, TalkBack,
and audio still need hands-on verification. For Windows x64, use the **Miropia NVGT Windows QA build** workflow's separate
[preview installer](docs/windows-preview.txt). The public release tags still
point to the original C# builds.

The standalone preview server listens on loopback only. Do not expose its
legacy transport or try to load C# account files into it.

## License

Miropia's own source code is licensed under the GNU General Public License,
version 3 only ([GPL-3.0-only](LICENSE)). Sounds have separate terms in
[LICENSE-SOUNDS](LICENSE-SOUNDS) and [their attribution file](client/sounds/ATTRIBUTION.md).
NVGT is a separate dependency under its own license.
