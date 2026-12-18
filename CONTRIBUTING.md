# Contributing to Miropia

**Miropia** is an audio-only game in C# (.NET 8). There are no visuals
at any point: if a change needs a picture to explain, it is the wrong
change. Speech and positional sound are the interface.

## Getting started

1. Install the .NET 8 SDK.
2. `dotnet build src/OpenWorld.sln`
3. `dotnet run --project tests/OpenWorld.Tests` — all tests must pass.
4. Run the client: `dotnet run --project src/OpenWorld.Client`
   ("Play on this computer" hosts a local world; no server needed.)
5. Run a server: set `OPENWORLD_DATA_KEY` to a long random secret,
   then `dotnet run --project src/OpenWorld.Server`.

## Rebuilding a playable copy

Run `bash build.sh` on Linux/macOS or `build.bat` on Windows, then choose
Build the game. Launch `OpenWorld.Client` (or `OpenWorld.Client.exe`) from
`dist/OpenWorld`. The build refreshes shipped world files but does not copy
source accounts, logs or ban lists into the package. Rebuilding preserves
existing local and dedicated-server saves and logs in that output folder.
Back up customized map and configuration files before rebuilding; shipped
files with the same names are replaced.

## Where things live

- Engine (tick, audio model, speech, menus, forms, vault): `src/OpenWorld.Engine`
- Protocol + session crypto: `src/OpenWorld.Shared`
- OpenAL / SDL2 / Prism backends: `src/OpenWorld.Backends`
- Server and game systems: `src/OpenWorld.Server`
- Client screens and session: `src/OpenWorld.Client`
- Data tools: `src/OpenWorld.Packer`
- Game content (data, not code): `server/items`, `server/npcs`,
  `server/recipes`, `server/map`, `server/data`

## House rules

- **Server authoritative.** Never let the client decide an outcome.
- **Content goes in data files**, ideally buildable through the
  in-game Builder. New hardcoded content is a bug.
- **Speech text is interface.** Announcements follow the form/menu
  grammar ("label, role, state"); role words come from
  `FormSpeechTable`, never hardcoded at a call site. Volumes are dB;
  the world is 50 cm units and kilograms, and unit conversion happens
  only in `Measure` at speaking time.
- **Nothing modal blocks the world.** Menus, forms and dialogues pump
  the session every iteration.
- **Update both changelogs**: `CHANGELOG.md` (developer) and
  `dist/changelog.txt` (plain language, newest first — players read
  this one in-game).
- Tests are dependency-free on purpose; add them to
  `tests/OpenWorld.Tests` in the same change.
