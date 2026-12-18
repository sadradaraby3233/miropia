# Miropia server

The authoritative C# server. Listens on UDP 37337.

## Start a standalone server

The server process needs `OPENWORLD_DATA_KEY` to encrypt and decrypt player
accounts. The normal offline client does not need this variable.

- **New local or test server:** generate a unique long random secret, save it
  securely, and set `OPENWORLD_DATA_KEY` before the first launch. Reuse the
  same key every time you start that server.
- **Existing server or copied player saves:** use the exact key already used
  for those saves. Ask the authorized host administrator to set it through the
  deployment's secret settings. Do not generate a replacement to get past the
  startup error; it will not open the old saves.

Set the variable in the shell or service that starts the server. Do not put the actual value in shell
history, committed files, chat, issue reports, or screenshots. The server
reads its process environment; a `.env` file alone is not loaded.

```sh
# Bash, from the repository root after setting the variable from your secret store:
dotnet run --project src/OpenWorld.Server
```

```powershell
# PowerShell, from the repository root after setting $env:OPENWORLD_DATA_KEY securely:
dotnet run --project src/OpenWorld.Server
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
