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

Run the client with `--text` for terminal announcements without game speech.
Use `--speech-and-text` if you want both speech and terminal announcements.
The default sends announcements to speech only when a speech backend is
available, because some screen readers also read terminal output. In the
world, press question mark for the current controls.

### SDL2 window

The Windows installer runs the game in an SDL2 window without a console.

Run the desktop project with `dotnet run --project src/OpenWorld.Client -- --sdl-window`
to try the resizable SDL2 window with physical keyboard input. Windows x64
builds copy both the [SDL2 DLL](../third_party/sdl2/README.md) and the
[OpenAL DLL](../third_party/openal-soft/README-OPENAL.txt) from the repo.
On other desktop platforms, install the audio libraries through your OS. The window is intentionally blank: speech
and game audio still provide the interface.
The opt-in development build still uses the console executable. Press F2 in
a writable field to open the touch keyboard
inside the same SDL2 window. The board also opens on edit focus when SDL2
detects a touch device.
