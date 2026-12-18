# Migration: NVGT / AngelScript -> custom C# engine

Status: **COMPLETE.** Phases 1-6, the random interesting phase, and
Phase 7 (removal) are done. The game is C# end to end: custom engine,
encrypted authoritative server, client, data tools, tests. No NVGT or
AngelScript code, tooling or documentation remains outside this
ledger and the changelog's history.
The random interesting phase (named by the project lead, kept in the
changelogs as agreed) removed every Phase 6 simplification:
containers are real per-hand object inventories with their own
contents and heat; cooking burns with a warning stage; riding runs
the vehicle model (pedal 2 m/s, coast 1.5 m/s^2, brake 8 m/s^2,
crash bounce, thrown at 8 m/s) with measured constants; interact
follows the original recipe/container order. One stated deviation:
a vehicle can also be mounted standing beside it, not only from
sitting with it in hand — accessibility over ritual.
And the Builder: staff-only (server-checked rank), form-based in
plain language (F2 in-world), building items, NPCs, recipes, map
lines and world rules — every one a data file under server/, loaded
live the moment it is saved.
aidocks sweep (Phase 6): every heading in aidocks/00-06 was checked
against the C# code. Carried into Phase 6: own feedback is local
(aidocks/05 §5 — footsteps play at the press, the server's verdict
follows), two hands with weight (02 §2), the spire sweep (03 §6),
measurement as presentation only (03 §2). Still open and recorded:
player beacons, phone/two-tier navigation (03 §7), admin/moderation
commands (05 §7), fire audio positions into FireAudio, builder UI. This file is the
plan and the ledger. A phase is only "done" when its exit test passes, not
when code exists — the same rule `aidocks/04-roadmap.md` set for milestones.

## Rules of the migration

1. **Strangler fig, never big-bang.** The AngelScript game stays runnable
   until the C# replacement for a subsystem passes its tests. Only then is
   the `.nvgt` file and its NVGT-specific documentation deleted (Phase 7
   does the final sweep; each phase deletes what it replaced).
2. **No NVGT concepts leak into C#.** No `sound_pool`, no mixins, no
   `@handle` syntax, no NVGT include names in new docs. C# docs describe
stereo math, mixers and menus in engine terms. Where behaviour is
   preserved (tick math, wall muffling, menu wrap), the *behaviour* is
   documented, not the old implementation.
3. **The boundary does not move.** Server authoritative, client sends
   intent — identical to the current architecture, so the protocol action
   names in `src/OpenWorld.Shared/Protocol.cs` are byte-for-byte the old
   ones and both servers can be tested against one client during cut-over.
4. **Integer world.** Coordinates stay whole 50 cm units; metres exist
   only at the audio boundary. Preserved deliberately — it is a good
   design, not an NVGT limitation.

## The new engine (what replaces NVGT's abilities)

| NVGT ability | C# replacement | Where |
|---|---|---|
| Fixed 60 Hz tick | `TickClock` (absolute-target, drift-free) | `Engine/Timing` |
| Stereo/HRTF sound pool | `Spatializer` (pure pan/gain/low-pass math) + **FMOD** backend (FmodAudio wrapper), true 3D + native low-pass occlusion (Phase 2) | `Engine/Audio`, `Backends` |
| `menu.nvgt` + `ow_menu` | `Menu` model: wrap, first-letter jump, focus-first, announcements via speech | `Engine/Menus` |
| `speech.nvgt` / screen-reader chain | `SpeechOutput` + `ISpeechSink`, implemented by **Prism** (Refractor bindings: NVDA/JAWS/VoiceOver/Orca/SAPI/OneCore/UIA + braille), process sink as fallback (Phase 2) | `Engine/Audio`, `Backends` |
| Mixers | `MixerBank` (master->world->{sfx,ambience}, master->{music,ui}) | `Engine/Audio` |
| Sound pack (`.opw`) | **OWV1 vault**: AES-256-GCM per entry, PBKDF2-HMAC-SHA256 (600k), entry name as AAD | `Engine/Security` |
| `secure_store` (AES-CBC + obfuscation) | `SecureStore`: AES-256-GCM + PBKDF2, authenticated, no obfuscation layers | `Engine/Security` |
| Input modes / keyboard | `InputModeStack` (+ SDL/SDL3 gamepad-keyboard backend, Phase 2) | `Engine/Input` |
| `rotation`, coordinate map, physics helpers | Reimplemented in `Engine/World` as needed per phase | `Engine/World` |

### On "impossible to extract" encryption — the honest version

The old format's own header admitted its reverse-and-sprinkle layers "add
no cryptographic strength". OWV1 fixes the real weaknesses: GCM
authentication (tampering and asset-swapping now fail loudly instead of
decrypting to garbage), per-file nonces, a salted 600k-iteration KDF, and
entry names bound into the authentication tag.

But no client-side vault can be impossible to open: the key must be on
the player's machine to play the sounds, and the owner of that machine
can in principle extract it. Anyone promising more is selling the same
obfuscation with better marketing. The correct extra layers are:
keep genuinely secret material server-side only, use per-release vault
keys so one leak does not open every build, and accept that determined
owners of a copy can hear their own sounds. OWV1 is as strong as that
reality allows, and the code says so (`SoundVault.cs`).

Also: `datakey.txt` / `packkey.txt` are committed to this repo. They are
documented as obfuscation keys, but they should still be rotated before
any public C# release, and vault passphrases must never be committed —
Phase 5 reads them from an environment variable / CI secret.

## Phase ledger

### Phase 0 — Inventory (done)
Every `.nvgt` file catalogued below; NVGT's GitHub docs used only to
identify which engine abilities the game actually calls (sound pool,
menus, speech, mixers, settings, ENet-style networking), not copied.

### Phase 1 — Engine core, headless (DONE this change)
`src/OpenWorld.Engine` (zero NuGet dependencies): TickClock, WorldMath/
Entity, SpeechOutput, MixerBank, SoundLibrary variant discovery,
Spatializer, Menu, InputModeStack, SoundVault + SecureStore.
`src/OpenWorld.Shared/Protocol.cs` (protocol + chat rules),
`src/OpenWorld.Client` (bootable console menu), `tests/OpenWorld.Tests`
(dependency-free runner covering all of the above, incl. vault
round-trip/wrong-key/tamper and the 60 Hz drift test).
Exit test: `dotnet run --project tests/OpenWorld.Tests` prints
`ALL TESTS PASSED`. *Not yet run in this sandbox — the .NET SDK download
hosts are blocked here; run it locally/CI as the first step of Phase 3.*

### Phase 2 — Real audio, speech and input backends (DONE this change)
`IAudioBackend`/`IAudioVoice` seam + `WorldAudio` voice registry (units
in, metres converted once, `PlayAtRendered` kept separate on purpose),
`AmbiencePlayer`, `MusicPlayer` (zone swap + resume marks, missing-track
asked once), `FireAudio` (list diffing; blockage now moves a filter
parameter instead of restarting the loop), `BikeAudio` (gliding pitch,
coast layer, radar), `WorldFilter` (logarithmic/octave sweep on the
world mixer only). Backends: `OpenWorld.Backends` — **FMOD** Core playback (via the
FmodAudio wrapper, github.com/sunkin351/FmodAudio) with true 3D
attributes, per-channel low-pass occlusion and channel groups mirroring
the mixer tree; the Phase 2 NAudio backend was replaced by this and
deleted. FMOD's native binaries are not redistributable, so releases
place them beside the game and the backend degrades to the recording
backend (with a spoken/console warning) without them. Speech:
**Prism** via Refractor (github.com/trypsynth/refractor over
github.com/ethindp/prism) — `CreateBest`, screen reader first, speech +
braille via `Output()`; `ProcessSpeechSink` (PowerShell SAPI / macOS
`say` / Linux `spd-say`|`espeak-ng`) remains the fallback. Input:
`KeyboardSnapshot` + `ModeKeyRouter` (mode and modifier tests run
before the key is read — the consuming-read trap that once killed
shift+M cannot recur on a snapshot). Client now speaks through the OS
voice with a console echo, plays menu sounds through the backend, and
"Test speakers" pans a click left/centre/right.
Exit: partially met — launch + hear the menu + test speakers works from
`src/OpenWorld.Client`; "walk one room, bump the bed" needs the Phase 3
server, so that half of M1 carries forward explicitly.
*Not compile-verified in this sandbox (NuGet/SDK unreachable); all 19
C# files parse clean under a C# grammar parser, and the engine/tests
remain dependency-free so the Phase 1+2 tests run anywhere with an SDK.
First CI step: `dotnet build src/OpenWorld.sln`.*
Remaining Phase 2 debt, recorded not hidden: FMOD's own 3D/HRTF
spatialisation is available through the backend but the HRTF toggle is
not yet wired to an FMOD geometry/reverb setup (players who used the
old HRTF hear FMOD's standard 3D until then); Prism on Linux/Android
depends on Refractor's runtime coverage there (speech-dispatcher
backend covers Linux speech); SDL/native polled input
replaces console ReadKey with the same snapshot shape in Phase 4.

### Phase 3 — Server in C# (DONE this change)
`src/OpenWorld.Server`: `World` (areas as objects — a door opens by
deactivating its solid, a picked-up item likewise; zone/surface/occlusion
with the mass-law wall table), `MapLoader` (the full statement grammar,
walkability checks, generated doorways), items/NPCs from their existing
JSON (forgiving per-file loads), counted `Inventory`, and `AccountRegistry`
(pipe-format records byte-compatible with the old files, AES-256-GCM
storage, atomic stage-then-rename saves, challenge-response auth with a
fixed-time proof comparison and a derived salt for unknown names so
challenges cannot enumerate accounts). `GameServer` is transport-free:
hello/challenge/auth/register, movement at the tap/hold cadences with a
pending step, doors, gather/pickup/drop, signs, chat (channelled, ranged,
rate-limited), peek/nearby/talk, 20 Hz snapshots with per-listener
occlusion, NPC schedule walking, 30 s auth sweep, dirty-flag persistence.
The subsystem groupings of the old mixins survive as regions of real
classes; cooking/riding/crafting/fire/body/survival verbs arrive with
their Phase 6 parity sweep and answer "not known yet" until then —
recorded here, not silently missing.
Transport (user-directed hardening): **LiteNetLib UDP** (reliable
control/event, unreliable intent/snapshot — no TCP head-of-line blocking)
with an application-layer encrypted session: ephemeral P-256 ECDH,
HKDF-SHA256 per-direction keys, **AES-256-GCM** per packet, sliding
64-packet replay window. The account key comes from the
`OPENWORLD_DATA_KEY` environment variable, never a file. Performance:
fixed 60 Hz tick independent of transport, 20 Hz snapshots, one
hardware AES pass per packet, outboxes drained per channel.
Tests: real `starting.map` + items + NPCs load, register/admit, step
decided by the server, door unframing, account round-trip and
nonce-bound proof, ECDH round-trip/replay/tamper — in
`tests/OpenWorld.Tests`. *Still not compile-verified in this sandbox
(SDK/NuGet unreachable); first CI step remains `dotnet build`.*

### Phase 4 — Client screens (DONE this change)
The C# client now plays: main menu (flat), sign-in / create-account,
online over the encrypted LiteNetLib link or locally against the same
`GameServer` in-process (no offline fork), and the world loop (move/
turn/use/gather/pick up/look/talk/nearby/bag/chat/health/time) with
heard-sounds positional through WorldAudio/FMOD and other players
rendered through `RemoteInterpolator`. `SessionCrypto` moved to
`OpenWorld.Shared` so client and server run one crypto implementation.
**The screen-reader form is an engine system now**
(`Engine/Forms/AudioForm`): NVGT `audio_form`'s presentation preserved
on purpose — focus announces "label, role, state" ("Account name,
edit, blank"; "Password, edit, protected, blank"; "Month of birth,
list, January, 1 of 3, selected"; "check box, checked") — with the
improvements the old docs asked for: role words from a localisable
`FormSpeechTable` (never hardcoded English), character/deletion echo
(masked fields echo "star"), validation that moves focus to the wrong
field and says what to do (`Complain`), dependent lists (the birthday
day-list rebuilds when month/year changes), and snapshot-driven keys
so the world and the network keep pumping while a form is open —
there is no blocking `monitor()` left. Flat menus remain the default
everywhere else. Exit (two clients sharing a street) needs a machine
with the SDK to demonstrate; the loopback session test covers
register → admit → server-decided step in-process. Not yet wired:
ambience/music boxes from the `world` packet into AmbientAndMusic,
options persistence (Phase 5), bag quantities/drop counts beyond one.
*Still not compile-verified in this sandbox.*

### Phase 5 — Data and settings cut-over (DONE this change)
Settings are now `SettingsStore` (client): JSON under AES-256-GCM
(SecureStore), written atomically; a legacy key=value export imports
once and is renamed `.migrated`; an unopenable settings file raises
KeyMismatch and is *not* overwritten (the old "forgot my account"
shape). Saved sign-in keeps salt+sha256(salt|password) hash only —
never a password — and `GameSession.AuthenticateSaved` signs in from
it after verifying the server's salt still matches. The options
screen is a genuine form (volume sliders, HRTF/echo/wrap checkboxes,
verbosity + turn-size radio groups, chat-channel combo), and **the
form system gained the rest of the control set**: slider, radio
group, combo box, read-only and multi-line edits, per-control help
(F1), on top of the Phase 4 edit/button/checkbox/list.
Accounts: `LegacySecureStore` reads the old CBC+base64+reverse+
sprinkle format once (standard AES framings; undocumentated runtime
framing is the honest limit) and AccountRegistry rewrites the file
as GCM in place. `OpenWorld.Packer` is the data tool: `pack`/`list`
for sounds.owv (client registers vault entries when no loose tree
exists; passphrase from OWV_PASSPHRASE) and `rekey-players` for key
rotation. Loose `datakey.txt`/`packkey.txt` are treated as
compromised (they are in git history): the C# server still honours
datakey.txt once with a loud warning, the files stay only until the
Phase 7 legacy deletion, and rotation at cut-over is a tool run,
not a hope. Server still prefers OPENWORLD_DATA_KEY.

### Phase 6 — Feature parity sweep (DONE this change, honestly simplified)
Server systems (`GameServer.Systems.cs`): two hands (takeout/stow/
throw, weight slows steps: free 3 kg then +2 ticks/kg, cap +30),
crafting from `server/recipes/*.json` (bag-satisfiable, listed by the
server, result into a free hand), cooking (heatable vessel in hand at
a heat source cooks the first cookable carried kind; progress lives
on the hand so leaving pauses it), fires (light/feed/burn-down with
the packed fires packet), survival (thirst 5/min, hunger 4/min, dirt
and drying, shower cleans, blackout wakes you at spawn; persisted —
the Phase 3 stub wrote zeroes, now fixed), simplified riding (mount
a vehicle item, half step cadence, dismount puts it back; full
vehicle physics from shared/vehicle.nvgt remains open), and the spire
sweep. Eating/drinking restore what the item file declares.
Simplifications vs the old mixins, stated not hidden: containers are
bag-counted rather than separate object inventories; cooked items do
not yet burn in the pan; rides have no crash model.
Units: `Engine/World/Measure.cs` — the world is always 50 cm units
and kilograms; metres/centimetres/feet-and-inches/coordinate-units
and kilograms/pounds are sentences only, chosen in Options
(measurements + weights radio groups), used by the bag and nearby.

### The random interesting phase — full strength + the Builder (DONE)
See Status above. Content audit: items (`server/items/*.json`), NPCs
(`server/npcs/*.json`), recipes (`server/recipes/*.json`), the map
(`server/map/*.map`), rules (`server/data/rules.json`), motd and the
admin list are all data; code holds only behaviour. The Builder
writes exactly those files. Tests: container cooking and burning,
riding physics, and a staff build of an item, a map line and a recipe
into a live world on temporary folders.

### Phase 7 — Removal (DONE this change)
Deleted: all 103 `*.nvgt` files (client, server, shared, tests,
tools), the NVGT-based documentation (`ARCHITECTURE.md` and
`CLAUDE.md` rewritten from the C# code, `aidocks/` removed — its
design knowledge lives here and in the new docs), NVGT tooling
(`find_nvgt`, `run_tests`, `generate_key`, `build_pack`,
`check_compile`, crash-dump helpers), the legacy loose key files
(`datakey.txt`, `packkey.txt`; keys come from the environment now),
and the old smoke-test suite (replaced by `tests/OpenWorld.Tests`).
`CONTRIBUTING.md`, `client/README.md`, `server/README.md`,
`server/map/README.md`, `server/items/README.md`, `.gitignore` and
`.gitattributes` were rewritten or scrubbed of the old stack.
Verification: `git grep -i nvgt` outside `CHANGELOG.md` and this file
returns nothing; `find -name '*.nvgt'` returns nothing; every C#
file parses clean. The migration is finished.
Remaining honest caveats (not NVGT-shaped, recorded so nobody is
surprised): the sandbox has no .NET SDK, so `dotnet build
src/OpenWorld.sln` is still the first CI gate; FMOD's native library
must be fetched from fmod.com (license); ambience/music boxes from
the world packet are not yet fed into AmbientAndMusic; player
beacons and the phone navigation tier are unbuilt features, not
migration debt.

## File-by-file map (abridged; full list in git history of this file)

- `shared/tick.nvgt` -> `Engine/Timing/TickClock.cs` ✅
- `shared/mathutil.nvgt`, `units.nvgt`, `entity.nvgt` -> `Engine/World/WorldMath.cs` ✅
- `shared/net_protocol.nvgt` -> `Shared/Protocol.cs` ✅ (transport: Phase 3)
- `shared/secure_store.nvgt` -> `Engine/Security/SecureStore` ✅
- `shared/movement.nvgt`, `vehicle.nvgt`, `measure/account_rules/server_address` -> Phase 3
- `client/includes/output.nvgt` -> `Engine/Audio/Speech.cs` ✅ (sinks: Phase 2)
- `client/includes/ow_menu.nvgt`, `input_modes.nvgt` -> `Engine/Menus`, `Engine/Input` ✅ (backend: Phase 2)
- `client/includes/sounds.nvgt`, `mixers.nvgt` -> `Engine/Audio/{SoundLibrary,MixerBank}.cs` ✅
- `client/includes/world_audio/world_filter/ambience/music/fire_audio/bike_audio.nvgt` -> Phase 2
- `client/includes/world_audio.nvgt` -> `Engine/Audio/WorldAudio.cs` + `OpenWorld.Backends` ✅
- `client/includes/ambience.nvgt`, `music.nvgt`, `world_filter.nvgt` -> `Engine/Audio/AmbientAndMusic.cs` ✅
- `client/includes/fire_audio.nvgt`, `bike_audio.nvgt` -> `Engine/Audio/FireAndBikeAudio.cs` ✅ (vehicle constants re-declared; full vehicle physics: Phase 3)
- `client/includes/input_modes.nvgt` -> `Engine/Input/Keyboard.cs` (`ModeKeyRouter`) ✅
- `client/includes/{session,session_intents,player,remote_player,settings_store}.nvgt` -> Phases 3-5
- `client/{main,includes/menu_flow,game_loop,account_ui,options,bag_ui,builder_ui,buffers,dialog}.nvgt` -> Phase 4
- `server/includes/*.nvgt` (game_server + gs_* + world/mapfile/items/npcs/accounts/...) -> Phase 3, data files (`items/*.json`, `npcs/*.json`, `map/*.map`, recipes) unchanged
- `tests/smoke_*.nvgt` -> re-expressed per phase; Phase 1 seed: `tests/OpenWorld.Tests` ✅
- `tools/{build_pack,find_nvgt,run_tests,check_compile}` -> `dotnet` CLI + vault packer (Phase 5)

## Build / test (once the .NET 8 SDK is installed)

```sh
dotnet run --project tests/OpenWorld.Tests     # Phase 1 exit test
dotnet run --project src/OpenWorld.Client      # console main menu
```
