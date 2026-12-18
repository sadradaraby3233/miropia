# Sounds to be included

The game looks every sound up by a logical name (like
`players/beacon`) and finds the file under `client/sounds/`. This
file lists the sounds the code asks for that are **not yet in the
sounds folder**, and exactly where to put them so the game just
works. Drop the file in, restart, done — no code change needed.

Sounds are `.ogg`. Numbered variants are welcome: `beacon1.ogg`,
`beacon2.ogg` next to each other are picked between automatically
and never repeat twice in a row.

## Missing — please add these

| Logical name | Put the file here | What plays it |
|---|---|---|
| `players/beacon` | `client/sounds/players/beacon.ogg` (create the `players` folder) | Player beacons (F4): a repeating tone at each nearby player's position, so people are findable by ear. A short, soft, neutral ping is right — it may play once a second. |

Sitting down needs **no** sound of its own: it plays the fall/land
sound of whatever surface you are standing on (`tiles/<surface>/fall`,
falling back to `player/land`). Standing up has its own sound,
`player/stand.ogg`, which already exists. If a surface has no fall
sound yet, add `client/sounds/tiles/<surface>/fall.ogg` for it.

## Optional — material-specific door sounds

Doors fall back to the generic `doors/dooropen` / `doors/doorclose`
sounds, so these are polish, not required. If you record them, name
them after the material and the game will prefer them:

| Logical name | Put the file here |
|---|---|
| `doors/wood` (open/close stems `doors/woodopen`, `doors/woodclose`) | `client/sounds/doors/` |
| `doors/standard` (same pattern) | `client/sounds/doors/` |
| `doors/couch` (same pattern) | `client/sounds/doors/` |

## Already covered (no action needed)

Everything else the code references exists today, including
`ui/menuclick`, `ui/menuenter`, `ui/notify`, `ui/online`,
`ui/offline`, `ui/pm`, `tiles/<surface>` for every surface in the
starting map, `walls/<material>`, `items/get/<kind>` (with the
`items/get` fallback), `cooking/fry`, `fire/*`, `vehicles/bike/*`
and `player/stand`, `player/blackout`.
