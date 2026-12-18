# Working in this repository

Miropia: audio-only multiplayer game, C# / .NET 8, custom engine.
Authoritative server; client is ears + keyboard. No visuals anywhere.

- Build: `dotnet build src/OpenWorld.sln`
- Test: `dotnet run --project tests/OpenWorld.Tests` (dependency-free runner)
- Architecture: `ARCHITECTURE.md`. Migration ledger: `MIGRATION.md`.
- Content is data under `server/` (items/npcs/recipes/map/data) and is
  built in-game by the staff Builder; do not hardcode content.
- Speech announcements follow the screen-reader grammar in
  `src/OpenWorld.Engine/Forms/AudioForm.cs`; unit conversion only in
  `Measure`; volumes in dB; world coordinates are whole 50 cm units.
- Both changelogs (`CHANGELOG.md`, `dist/changelog.txt`) are updated
  with every player-visible change.
