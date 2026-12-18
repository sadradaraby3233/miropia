# Miropia client

The player-facing game. Run it with:

```sh
dotnet run --project src/OpenWorld.Client
```

- Keep the loose `sounds/` tree. OpenAL plays Ogg Vorbis and PCM/float WAV
  with 3D positioning, and supports HRTF and wall muffling when available.
  If OpenAL cannot open an output device, SDL2 provides a stereo fallback
  with direction, distance gain and wall muffling, but no HRTF. Neither
  backend plays directly from the encrypted sound archive. Speech uses
  Prism and the player's screen reader automatically.
- Settings live beside the executable (`settings.json`, encrypted;
  per-machine key in `settings.key`). They are per machine, never per
  character.

For terminal diagnostics on Windows, explicitly build with
`-p:MiropiaWindowsWindow=false`. Run that build with `--text` for terminal
announcements without game speech.
Use `--speech-and-text` if you want both speech and terminal announcements.
The default sends announcements to speech only when a speech backend is
available, because some screen readers also read terminal output. In the
world, press question mark for the current controls.

### SDL2 window

On Windows, the installer and regular source builds launch the game in an
SDL2 window without creating a console. If you start the game from a terminal
that you already opened, that terminal stays open. On other desktops you can
try the SDL2 window with `dotnet run --project src/OpenWorld.Client -- --sdl-window`.

Windows x64 builds copy the [SDL2 DLL](../third_party/sdl2/README.md) and the
[OpenAL DLL](../third_party/openal-soft/README-OPENAL.txt) from the repo. On
other desktop platforms, install the audio libraries through your OS. The
window is intentionally blank during play: speech and game audio provide the
interface. Press F2 in a writable field to open the keyboard in the same
window. It also opens on edit focus when SDL2 detects a touch device.
