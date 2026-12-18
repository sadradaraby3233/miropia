# Miropia server

The authoritative C# server. Listens on UDP 37337.

```sh
OPENWORLD_DATA_KEY="<a long random secret>" dotnet run --project src/OpenWorld.Server
```

- Accounts: one AES-256-GCM `.plinfo` per player in `server/players/`
  (never commit live player data).
- Content is data: `items/`, `npcs/`, `recipes/`, `map/`,
  `data/rules.json`, `motd.txt`, `admins.txt` (bootstrap staff list).
- Staff can build content in-game with the Builder (F8): items,
  people, recipes, map lines and world rules are written to those
  files and load live.
- Rotate keys with `OpenWorld.Packer rekey-players` (keys via
  `OW_OLD_KEY` / `OW_NEW_KEY` environment variables).

Before changing builds or rotating keys, stop the server and back up
`server/players/`. Older builds may not preserve fields added to saved
accounts in newer versions.
