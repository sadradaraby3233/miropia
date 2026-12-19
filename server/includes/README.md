# server/includes

Server-side includes. Everything here runs with authority and may be trusted;
nothing here is ever shipped to a client.

`game_server.nvgt` is the core — all the state, the start-up, the tick and the
dispatch. The `gs_*.nvgt` files are its subsystems as **mixins**: AngelScript
has no partial classes, so `mixin class gs_riding { ... }` and
`class game_server : gs_session, gs_riding, ...` copies each one's methods into
the class. One class, one set of fields, verbs grouped by subsystem. Adding a
subsystem is a new `gs_*.nvgt` and a name in that declaration.

| File | What it owns |
|---|---|
| `game_server.nvgt` | State, start-up, the tick, dispatch, the timed jobs |
| `gs_session.nvgt` | Who is connected, proving who they are, saving them |
| `gs_movement.nvgt` | Stepping, jumping, gravity, posture, dragging, doors |
| `gs_hands.nvgt` | Two hands and the things in them; gathering; enter |
| `gs_people.nvgt` | Chat, staff commands, NPCs, the person menu, trade, work, the clock |
| `gs_cooking.nvgt` | Heat, time and a pan |
| `gs_fire.nvgt` | Striking a light, feeding one, letting it go out |
| `gs_riding.nvgt` | The bike, ridden by the server |
| `gs_body.nvgt` | Health, injury, getting up |
| `gs_senses.nvgt` | The camera (a point) and the spire (a whole line) |
| `gs_tracking.nvgt` | Following one thing, pinging where it is, and arrival |
| `gs_builder.nvgt` | Building the map from inside it; staff only |
| `gs_crafting.nvgt` | `T`: what your two hands make together |
| `gs_water.nvgt` | Space: using the one hand you have selected |
| `world.nvgt` | Zones, surfaces, collision, heat, what a wall does to a sound |
| `mapfile.nvgt` | The map file parser |
| `doors.nvgt` | Solids that open — and stop occluding when they do |
| `signs.nvgt` | Words pinned to a place |
| `items.nvgt` | Item kinds (affordances) and loose things on the ground |
| `itemfiles.nvgt` | Items and recipes, one JSON file each |
| `fires.nvgt` | A fire: fuel that runs down, and heat while it does |
| `inventory.nvgt` | A counted bag |
| `npcs.nvgt` | People with routines, one JSON file each |
| `accounts.nvgt` | The encrypted account records, written atomically |
| `playername.nvgt` | A name becomes a filename; sanitised first |

Use NVGT natives and the bundled includes. Never `bgt_compat.nvgt`.
