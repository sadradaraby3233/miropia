# The Equalizer ledger

In **The Equalizer phase** the old game's entire source (23,431 lines
including its tests, preserved in git history on the previous
development branch) was inventoried file by file and read against the
C# port. This is the ledger: what the old game did, whether the port
does it, and — where it does not — why not, in the open. "Equal" means
same behaviour and same numbers, not same-shaped code.

## Server

| Old file | What it holds | Status |
|---|---|---|
| `game_server.nvgt` | dispatch, heard-at sounds, world packet, logging | Equal (dispatch covers every verb; per-listener blockage on heard sounds) |
| `gs_session.nvgt` | hello/exists/register/auth, MOTD, deny reasons, bootstrap admins | Equal (challenge-response auth; see Security notes in MIGRATION.md — deliberately stronger crypto) |
| `gs_movement.nvgt` | steps/taps, climb, jump/fall physics, doors, sit/drag, underfoot crushing, rolling things | Equal except rolling loose vehicles (below). Sit = surface fall, stand = `player/stand`, both heard by others |
| `gs_body.nvgt` | landing damage, broken legs, healing, heartbeats | Equal: safe 6 m/s, 80/m/s over, break at 9 m/s, mend 6 min, heal 10/3 s |
| `gs_hands.nvgt` | hands, pickup/throw/drop, gather, signs, showers | Equal |
| `gs_crafting.nvgt` / `gs_cooking.nvgt` / `gs_fire.nvgt` | containers, cooking with burning, fires and lighting | Equal (raised to full strength in the random interesting phase) |
| `gs_water.nvgt` | space-key order: fill before use, drink from source, water capacity from vessels | Equal in behaviour; vessel water capacity is the one approximation (noted in MIGRATION.md) |
| `gs_survival.nvgt` | thirst/hunger/dirt/wet rates, blackout at 1000 | Equal — same numbers, driven from `server/data/rules.json` |
| `gs_people.nvgt` | chat + throttle, slash commands, PMs, NPC talk/trade/buy/sell/barter/give, job contracts, game clock, nearby | Equal as of this phase: `/pm /r /give /heal /bone /promote /demote` (silent swallow for non-staff, bootstrap admin undemotable), 45-tick chat throttle, talk range 6 units, one-real-hour day with the original time phrasing, NPCs in nearby |
| `gs_riding.nvgt` / `shared/vehicle.nvgt` | measured bicycle physics, crash model | Equal (100 + 50/m/s crash, throw at 8 m/s) |
| `gs_tracking.nvgt` | server-held follow target, lists (M/K/Y), 42-tick pings, arrival/lost | Equal as of this phase |
| `gs_senses.nvgt` | spire sweep + camera peek | Equal (sweep one press, dedupe, stops at solids; peek describes a point) |
| `gs_builder.nvgt` | staff builder writing map/data files | Equal for build; `unbuild` still open (below) |
| `world.nvgt` / `mapfile.nvgt` | areas, priorities, blockage (mass law), doors, scan | Equal |
| `items.nvgt` / `itemfiles.nvgt` / `inventory.nvgt` | item catalogue, sizes, loose items | Equal, including `crushes` data now honoured (step_underfoot) |
| `npcs.nvgt` | schedules, lines, trader prices | Equal |
| `accounts.nvgt` / `playername.nvgt` / `shared/account_rules.nvgt` | account records, name rules, age maths | Equal; storage encryption stronger than the old sprinkle cipher by design |

## Client

| Old file | Status |
|---|---|
| `game_loop.nvgt` (key bindings) | Equalised this phase: arrows move, Q/E turn, F facing, Enter talks, Space uses (Ctrl+Space jumps), G pickup / Shift+G gather, T hands together, P nearby, X trade, J work, `/` chat, S thirst, U hunger, Shift+W dirtiness, W run toggle, C time, H health, M/K/Y follow lists, N query / Shift+N stop, PgUp/PgDn climb, `.` drag. Two deliberate deviations: your F1–F4 assignments (players form, server info, ping, beacons) override the old F1–F4 by your own instruction, and A/D strafe is kept alongside arrows |
| `session.nvgt` (packet handling) | Equal, plus this phase's `offer`/`trackables`/`tracked` position answers |
| `buffers.nvgt` (speech review) | Partial: speech history exists engine-side; dedicated review keys are still open |
| `bag_ui` / menus / forms | Equal via AudioForm (screen-reader grammar preserved) |
| `world_audio.nvgt` / `bike_audio.nvgt` | Equal (variants, fallbacks, wall muffling, bike pitch glide) |
| `ambience.nvgt` | Open: ambience/music boxes are in the world packet but not yet fed to the mixer |
| `builder_ui.nvgt` | Equal via the staff Builder form (F8) |

## Still open, honestly

- Rolling loose vehicles after a moving dismount (physics exists; the
  rolling sound/position step is not ported).
- Builder `unbuild` (removing a built statement in-game).
- Speech-review buffer keys (comma/period history browsing).
- Ambience/music boxes wired to the mixer; player-beacon volume curve.
- The roaming camera beyond the spire sweep and peek.
- NPC schedules pathfinding polish (NPCs walk their schedules, but do
  not yet route around new obstacles mid-leg).

## Security note

Two places are *deliberately* not equal: passwords and the sound
vault. The old sprinkle/XOR store and session scheme were replaced
with AES-256-GCM, ECDH/HKDF session keys and replay protection
(Phases 1–3). Equalising those back down would be a downgrade, so the
difference is recorded here rather than silently "fixed".
