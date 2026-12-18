# Miropia C# engine and game

Use the .NET 8 SDK from the repository root:

```sh
dotnet build src/OpenWorld.sln -c Release
dotnet run --project tests/OpenWorld.Tests -c Release
dotnet run --project src/OpenWorld.Client
```

Choose **Play on this computer** to play without a dedicated server. Once
inside the world, press question mark for the current key guide. The client
uses FMOD when the native library is present and otherwise plays the loose
Ogg Vorbis and supported WAV files through SDL2. Speech goes through Prism
or a system speech fallback; `--text` is useful for debugging announcements.

`OpenWorld.Engine` is the dependency-free audio, input, timing, form and
world-math core. `OpenWorld.Backends` connects it to audio and speech
systems. `OpenWorld.Shared` contains the wire protocol. `OpenWorld.Server`
owns simulation, content loading and account storage. `OpenWorld.Client`
is the keyboard and audio client, and `OpenWorld.Packer` handles data tools.

See [architecture](../ARCHITECTURE.md) for component boundaries,
[validation](../docs/validation.md) for what to test, and
[migration](../MIGRATION.md) for the project's history.
