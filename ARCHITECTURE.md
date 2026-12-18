# Miropia architecture (C#)

**Miropia** is an audio-only multiplayer world. There are no visuals:
players navigate by positional sound and speech through their screen
reader. The whole game — custom engine, authoritative server, client —
is C# on .NET 8. (Migration history: `MIGRATION.md`.)

## Projects (`src/`)

| Project | What it is |
|---|---|
| `OpenWorld.Engine` | The custom engine. Zero package dependencies: fixed 60 Hz tick, world maths, spatial audio model (pan/gain/low-pass occlusion), sound library, speech with priorities, menus, speech-only forms, the OWV1 encrypted sound vault, measurement sentences. |
| `OpenWorld.Physics` | Jolt-backed continuous physics (JoltPhysicsSharp, MIT): colliders rebuilt from live areas on a structure version, ballistic throws and kicks, ridden-vehicle bodies, momentum falls, person capsules, per-surface contact response. The tile world stays authoritative; simulation answers come back as whole tiles. |
| `OpenWorld.Shared` | Wire protocol constants, chat rules, and the encrypted-session cryptography (ECDH + HKDF + AES-256-GCM) shared by client and server — one implementation, both halves. |
| `OpenWorld.Backends` | OpenAL spatial audio, SDL2 stereo fallback, and Prism speech (`Refractor`) behind the engine backend interfaces, with a system speech fallback. |
| `OpenWorld.Server` | The authoritative server (`GameServer`), LiteNetLib UDP transport, world/map/items/NPCs/accounts, game systems, and the Builder's server half. |
| `OpenWorld.Client` | The player client: menus, screen-reader forms, encrypted online link, or the same server hosted in-process for playing alone. |
| `OpenWorld.Packer` | Data tools: pack/list the sound vault, rotate account keys. |
| `tests/OpenWorld.Tests` | Console regression suite, including client/server, recorded audio and loopback UDP tests. |

## Rules that shape everything

- **The server is the game; the client is ears + keyboard.** Clients
  send intent; the server decides outcomes. There is no separate
  single-player code path — playing alone hosts the same `GameServer`
  in-process (`LoopbackLink`).
- **Fixed 60 Hz simulation tick**, independent of transport and
  rendering. Input is polled every iteration; a press can never be
  destroyed by being read. Menus and forms pump the world — nothing
  modal starves the connection.
- **The world is whole 50 cm units and kilograms.** Metres, feet,
  pounds and friends are sentences produced at speaking time
  (`Measure`), never a second coordinate system.
- **Content is data.** Items, NPCs, recipes, the map, world rules,
  motd and admins are files under `server/`; staff build them in-game
  with the form-based Builder (server-checked rank). Code holds only
  behaviour.
- **Sound is positional and occluded**: every listener hears the world
  through per-listener wall blockage (mass law → low-pass), rendered
  by OpenAL or the SDL stereo fallback; speech goes through Prism to the player's own screen
  reader, with braille, at their voice and speed.

## Network and security

LiteNetLib UDP: reliable control/event channels, unreliable
intent/snapshot channels (no head-of-line blocking; snapshots at
20 Hz). Every session is encrypted: ephemeral P-256 ECDH,
HKDF-SHA256 per-direction keys, AES-256-GCM per packet, sliding
replay window. Passwords never cross the wire (challenge-response
inside the encrypted channel). Account files are AES-256-GCM,
replaced from a complete staged copy. Movement checkpoints are coalesced;
item/money changes write on the next tick, and clean exits flush immediately.
The server account key comes from
`OPENWORLD_DATA_KEY`. The client sound vault (`sounds.owv`, OWV1) is
per-entry AES-256-GCM; its honest limit — a key shipped to a player's
machine is extractable in principle — is documented in
`SoundVault.cs`. Real secrets never ship in it.

## Forms speak like a screen reader

Speech-only forms (`OpenWorld.Engine/Forms/AudioForm`) announce
label, role and state — "Account name, edit, blank", "Password, edit,
protected", "Month of birth, list, January, 1 of 3, selected",
"check box, checked" — because that is the presentation players
know. Role words are localisable (`FormSpeechTable`), typing echoes
(masked fields echo "star"), validation moves focus to the wrong
field, and flat menus remain the default everywhere else.

## Build and test

```sh
dotnet build src/OpenWorld.sln
dotnet run --project tests/OpenWorld.Tests
dotnet run --project src/OpenWorld.Server     # needs OPENWORLD_DATA_KEY
dotnet run --project src/OpenWorld.Client
```

Windows x64 includes OpenAL Soft and SDL2. OpenAL is the primary output
for loose Ogg Vorbis or supported WAV assets. If it cannot open an output
device, the client falls back to SDL2 stereo. Stereo fallback does not support HRTF or encrypted vault
playback. Speech uses Prism when available and otherwise tries a system
voice. See [validation](docs/validation.md) for the tested paths and limits.
