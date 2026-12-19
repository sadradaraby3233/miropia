# client/includes

Our own client-side NVGT scripts. NVGT's bundled includes (`menu.nvgt`,
`form.nvgt`, `sound_pool.nvgt`, `speech.nvgt`, `settings.nvgt`) are **not**
copied here — resolve them with `python tools/find_nvgt.py`. Never
`bgt_compat.nvgt`.

`client/main.nvgt` is the index: every client global is declared there, and
[ARCHITECTURE.md](../../ARCHITECTURE.md) says how the pieces talk.

| File | What it is |
|---|---|
| `session.nvgt` | The socket. The handshake, and every packet the server sends |
| `session_intents.nvgt` | Every packet the client sends. A mixin of `session` |
| `game_loop.nvgt` | The loop while in the world: keys in, sound out |
| `menu_flow.nvgt` | The main menu, and the ways into the world |
| `remote_player.nvgt` | Somebody else, interpolated so they do not wobble |
| `player.nvgt` | Our copy of ourselves. Presentation state only |
| `world_audio.nvgt` | Every sound the client makes, through `sound_pool` |
| `sounds.nvgt` | Logical names to files; variants discovered at startup |
| `mixers.nvgt` | One volume per category |
| `ambience.nvgt` | The map's ambience boxes, as ranged loops |
| `music.nvgt` | One track at a time, and the map areas that change it |
| `fire_audio.nvgt` | Fires, heard from the list of them rather than from events |
| `bike_audio.nvgt` | Riding: one movement loop, and the radar for a wall ahead |
| `output.nvgt` | `say()`: speech with priorities and interruption |
| `input_modes.nvgt` | Exactly one thing owns the keyboard at a time |
| `ow_menu.nvgt` | Flat menus, over `menu.nvgt` |
| `dialog.nvgt` | A message that waits for you |
| `account_ui.nvgt` | The create-account and set-account forms |
| `options.nvgt` | The settings screen |
| `bag_ui.nvgt` | The bag, browsed — and used as a chooser for giving and bartering |
| `builder_ui.nvgt` | The map builder, driven by the list the server sends |
| `buffers.nvgt` | What was said, sorted so it can be found again |
| `settings_store.nvgt` | The encrypted settings file |

## The client decides nothing

It sends intent and turns the answer into sound. What it *is* allowed to decide
is what the player hears right now — footsteps, menu sounds, bumps and speech
play immediately from local prediction, never after a round trip
([non-negotiable 3](../../CLAUDE.md#non-negotiables)).

**A screen never waits for a round trip either.** A key press asks and records
what it asked for; the loop opens the screen when the answer lands. See
*Asking the world something* in [ARCHITECTURE.md](../../ARCHITECTURE.md).

See [aidocks/02-input-and-menus.md](../../aidocks/02-input-and-menus.md).
