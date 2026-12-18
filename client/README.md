# Miropia client

The player-facing game. Run it with:

```sh
dotnet run --project src/OpenWorld.Client
```

- Keep the loose `sounds/` tree. Both native FMOD playback and the
  SDL fallback read loose assets. The build can also create an encrypted
  `sounds.owv` archive, but playback from that archive is not wired.
- FMOD's native library (from fmod.com — it cannot be redistributed)
  goes beside the executable for FMOD audio. If FMOD is unavailable,
  the included SDL2 stereo fallback plays the loose Ogg Vorbis and
  PCM/float WAV assets in `sounds/`. It supports stereo direction,
  distance gain and wall muffling, but not HRTF or encrypted packs.
  Speech uses Prism and the player's screen reader automatically.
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
to try the resizable SDL2 window with physical keyboard input. SDL2 must be
installed (on Windows, put `SDL2.dll` beside the executable). The window is
intentionally blank: speech and game audio still provide the interface.
The opt-in development build still uses the console executable. Press F2 in
a writable field to open the touch keyboard
inside the same SDL2 window. The board also opens on edit focus when SDL2
detects a touch device.
