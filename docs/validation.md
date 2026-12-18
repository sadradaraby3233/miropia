# Miropia validation and open checks

Run these from the repository root with the .NET 8 SDK:

```sh
dotnet build src/OpenWorld.sln -c Release
dotnet run --project tests/OpenWorld.Tests -c Release --no-build
```

The test process exits nonzero on failure. It creates throwaway worlds and
accounts; never point a smoke test at a live world. The UDP integration test
binds loopback on an available port and exchanges ordinary game traffic.

## What the current pass checked

| Area | Evidence |
|---|---|
| Client, input and speech | Keyboard-driven Linux session: sign-up with a pause, bundled changelog, question-mark topics, NPC greeting, F5 language selection, return from menus and disconnect. Tests assert one opening utterance containing the menu context and first choice. |
| Audio and world content | Linux SDL output measured with real loose assets: left/centre/right speaker cues, in-world ambience and silence after exit. A music test map produced the expected 9 dB gain change in both channels without panning and fell silent on exit. Tests cover track changes and resume, fire lifecycle and occlusion, and NPC surface footsteps. |
| Server gameplay | Server runs NPC detours and schedules even without a player; the trade menu stays tied to an NPC; closed shops do not alter wallets or bags. Tests exercise fuel, cooking and saved NPC recognition after restarting the world. |
| Storage and timing | Tests exercise encrypted account and settings replacement, interrupted legacy recovery, checkpoint retry, held items and cooking progress after a restart, and simulated 24-hour clock arithmetic. Rebuilding a Linux package over seeded local and host world folders preserved records, logs and bans. |
| Shared protocol and transport | Live dedicated server and client tested online registration, clean server shutdown, and client return to the menu. Integration tests round-trip 300 normal pings and verify chat channel isolation and Unicode handling. |
| Data and build tooling | Checked all tracked JSON for parse errors, checked NPC and recipe item references, and checked the starting map's three ambience declarations against shipped files. Linux self-contained client and dedicated server were built. Windows x64 client and native SDL2 DLL were cross-published, not run. |

## What this does not establish

- The source pass was focused. It is not a line-by-line sign-off, a security
  audit, a multi-day soak, or proof of every platform and settings combination.
- Real NVDA, JAWS, VoiceOver, and hardware OpenAL playback still need device
  testing. Terminal announcements verify text and order, not a screen
  reader's voice or pronunciation. The SDL fallback is stereo, not HRTF.
- Use loose sounds to play. The packer can create and read an encrypted sound
  vault, but the current playback backends do not open sound entries from it.
- The starting map does not nominate a music track; authored test zones
  do. Music settings are available in Options, not on menu Page Up/Down.
- NPC routing looks for a bounded short detour. It does not promise to reach
  unreachable destinations or open closed doors. Crowded or custom maps
  need their own playtest.
- Position-only changes are checkpointed periodically. Normal exit saves
  immediately; a crash can lose movement after the latest checkpoint.
- Back up real player files before upgrading or rotating keys. Older builds
  can read the base fields but may drop newer fields when writing an account.
