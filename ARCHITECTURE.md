# Architecture

How openworld is put together, and why. Read this before adding a system.
The design specs in `aidocks/` say what the game *is*; this says where the
code for it *lives* and how the pieces talk to each other.

## The one idea

**The server is the game. The client is a pair of ears and a keyboard.**

Every outcome — a step, a price, what is in your hand, whether the egg has
burnt — is decided by `game_server` and sent to the client. The client sends
*intent* ("I would like to step forward", "I pressed space") and turns what
comes back into speech and sound. It never computes a position, never checks a
balance, never decides that a bike can be ridden. There is no single-player
code path: playing alone is the client starting a `game_server` in-process and
connecting to it over the loopback, exactly as it would connect to anyone
else's.

The consequence for anyone adding a feature: it goes in the server first, as a
verb the client can ask for. Then the client gets a key that asks, and a sound
for the answer. Writing the rule on the client "for now" is the one mistake
here that is expensive to undo.

## The shape

    client/                 the player's side: input, audio, menus
      main.nvgt             entry point and the index of every client global
      includes/
        menu_flow.nvgt      main menu; logging in, creating and setting an account
        game_loop.nvgt      the loop while in the world: keys in, sound out
        session.nvgt        the socket: handshake, and every packet the server sends
        session_intents.nvgt  every packet the client sends (a mixin of session)
        remote_player.nvgt  somebody else, interpolated so they do not wobble
        player.nvgt         our copy of ourselves: presentation state only
        world_audio.nvgt    every sound the client makes, through sound_pool
        sounds.nvgt         logical sound names to files, variants discovered
        mixers.nvgt         one volume per category
        ambience.nvgt       the map's ambience boxes, as ranged loops
        music.nvgt          one track at a time, and the map areas that change it
        fire_audio.nvgt     fires, heard from the list of them rather than from events
        bike_audio.nvgt     what riding sounds like, and the radar that warns of a wall ahead
        output.nvgt         say(): speech with priorities and interruption
        input_modes.nvgt    exactly one thing owns the keyboard at a time
        ow_menu.nvgt        flat menus, over menu.nvgt
        dialog.nvgt         a message that waits for you
        account_ui.nvgt     the create-account and set-account forms
        options.nvgt        the settings screen
        bag_ui.nvgt         the bag, browsed. Everything picked up lands here
        builder_ui.nvgt     the map builder: mark two corners, hear the palette
        buffers.nvgt        what was said, sorted so it can be found again
        settings_store.nvgt the encrypted settings file
      sounds/               assets; see its README
    server/                 the authoritative world
      server.nvgt           standalone entry point
      includes/
        game_server.nvgt    the core: state, start-up, the tick, dispatch
        gs_session.nvgt     who is connected; proving who they are
        gs_movement.nvgt    stepping, jumping, gravity, posture, dragging, doors,
                            and what your feet do to what is under them
        gs_hands.nvgt       two hands and the things in them; gathering; enter
        gs_people.nvgt      chat, staff commands, NPCs, the person menu, trade, work, giving, the clock
        gs_cooking.nvgt     heat, time and a pan
        gs_riding.nvgt      the bike, ridden by the server
        gs_body.nvgt        health, injury, getting up
        gs_senses.nvgt      the camera: what is at a point. The spire: what is along a line
        gs_tracking.nvgt    following one thing, and where it is now
        gs_builder.nvgt     building the map from inside it; staff only
        gs_crafting.nvgt    T: what your two hands make together
        gs_water.nvgt       space: using the one hand you have selected
        gs_fire.nvgt        striking a light, feeding one, letting it go out
        fires.nvgt          a fire: fuel that runs down, and heat while it does
        itemfiles.nvgt      items and recipes, one json file each
        world.nvgt          zones, surfaces, collision, heat, what a wall does to a sound
        mapfile.nvgt        the map file parser
        doors.nvgt          solids that open, and stop muffling when they do
        signs.nvgt          words pinned to a place, read by standing in one
        items.nvgt          item kinds (affordances) and loose items on the ground
        inventory.nvgt      a counted bag
        npcs.nvgt           people with routines, one json file each
        accounts.nvgt       the encrypted account records, written atomically
        playername.nvgt     a name becomes a filename; sanitised first
      items/          one json file per kind of thing
      npcs/           one json file per person
      recipes/        one json file per recipe
      map/, players/, logs/, motd.txt, admins.txt
    shared/                 both halves depend on these; a disagreement is a desync
      tick.nvgt             the fixed 60 Hz tick
      net_protocol.nvgt     channels, action names, field readers
      movement.nvgt         step length and cadence
      vehicle.nvgt          vehicle: an entity with the numbers that make a bicycle a bicycle, and the ride physics; bicycle inherits it
      entity.nvgt           anything with a place: kind, name, position, distance
      mathutil.nvgt, account_rules.nvgt, secure_store.nvgt
    tests/                  headless smoke tests, one per system
    tools/                  find_nvgt, run_tests, check_compile, build_pack, import_sounds

### `game_server` is one class in eight files

AngelScript has no partial classes, but it has **mixins**: `mixin class
gs_riding { ... }` and `class game_server : gs_session, gs_movement, ...`
copies each mixin's methods into the class. The result is one class, with one
set of fields (all in `game_server.nvgt`), whose verbs are grouped by
subsystem. A mixin method can call anything on the class, private included.
Add a subsystem by adding a `gs_*.nvgt` and listing it in the class
declaration. `session` on the client is split the same way (`session_intents`).

## The tick

Gameplay never reads a wall clock. `shared/tick.nvgt` turns elapsed
microseconds into a count of 60 Hz ticks; the server advances physics,
cooking, riding and healing by that count in `poll()`, and every rate in the
game is "per tick" (`WALK_STEP_TICKS`, `BIKE_PEDAL_COOLDOWN_TICKS`,
`HEAL_EVERY_TICKS`). A machine that runs the loop slower takes more ticks per
iteration; it does not run the game slower.

`wait(5)` is a *minimum*, never an interval. Tests that wait on the simulation
wait on `srv.tick` (`pump_ticks`), not on a number of iterations — three of
them once did, and passed only while iterations happened to be fast.

Input is polled every iteration, never gated on a tick: `key_pressed()` is
edge-triggered, and an iteration that produced no tick would drop the press.

## What a wall does to a sound

A wall does not just make what is behind it quieter — it makes it **duller**,
and that is the cue a listener uses to place something on the other side of
one. The physics is the **mass law**: transmission loss rises about 6 dB for
every doubling of frequency and every doubling of surface mass, so a wall takes
the top off a sound before it takes the level off.

`world::blockage_between(a, b)` marches the line in quarter metres and adds up
each wall's material weight (`wall_mass` — stone and concrete heavy, wood
middling, cloth barely there), returning one number from 0 to 1. That number
rides along with anything positioned: per peer in the snapshot, and on every
`ACT_HEARD`. It is **per listener**, because how buried something is is a fact
about the pair and not about either — the same crash is clear to the person in
the room and dull to the one behind the wall, so `heard_at` sends one packet
each rather than broadcasting one.

`world_audio::muffle` turns it into sound: the cutoff falls from 22 kHz toward
300 Hz and the level drops up to 9 dB. The filter goes on the **individual
sound** (`pool.items[slot].handle.effects_chain`), not on a mixer, because two
things at one moment can be buried differently.

**An open door is a hole for sound, with no code of its own.** Opening one
unframes its area, so the march walks straight down the doorway and finds
nothing. Closing it puts the wall back.

**Why not the physics engine.** `reactphysics.cpp` is available, and using it
here would mean mirroring every wall into a second collision world — a second
definition of what is solid, which is the one thing this project refuses to
have. The coordinate map is already the truth about solidity, and marching it
is the same computation.

## How big a thing is, and what that decides

A loose thing used to be a point with a name, which made every question about
it a question about distance — near enough to pick up, near enough to bump. A
bicycle and a match are not the same thing a metre away, so a kind now carries
two numbers: how far across it is on the ground, and how tall it stands.

Those two answer both questions on their own, and there is no list anywhere of
which items are solid:

- **Height at or above `STEP_OVER_HEIGHT`** — your foot cannot land on it, so
  it is solid. `item_catalogue` frames it into the coordinate map as it lands
  (`AREA_SOLID | AREA_ITEM`) and unframes it when it is picked up, which is the
  doors' mechanism. The coordinate map stays the only truth about what is
  solid; a second collision world is the one thing this project refuses to have.
- **Height below it** — your foot lands on it, so you walk over it, and it may
  not survive that. `crushes` says what it becomes and how long a foot has to
  stay on it. `step_underfoot` accumulates contact per tick and starts again
  after a gap, so walking over a match is safe and standing on it is not.

`AREA_ITEM` is the flag that says *solid, but not part of the building*. Three
things care: the places menu leaves them out, the camera calls them things
rather than walls, and `blockage_between` skips them, because a bicycle is not
a panel however solid it is to walk into.

## Weight is paid by the hands, and the rule is shared

What the two hands hold is added up, and past `CARRY_FREE_KG` every step costs
extra ticks (`carry_extra_ticks`, `shared/movement.nvgt`). The server applies it
in `step_cadence`; the client applies the same function to decide when to ask,
because a client asking faster than the server will grant spends most of its
intents being refused, and two halves disagreeing about the pace is what
`shared/` exists to prevent.

Only the number crosses. The item catalogue is never sent to a client, so
`hands_kg` rides on both the state packet and the hands packet -- the second
because a hand change sends no state, and the client would otherwise ask at the
old pace until it next moved.

## Reaching is directional, and it is one question

Every verb that touches a loose thing — enter, pick up, drag — asks
`items.in_front_of(x, y, z, facing)` and nothing else. The thing has to be in
the tile one step ahead, in the direction faced.

That replaced three different radii (1.5 m for enter and pick-up, 0.5 m for
drag), which between them let you take a thing behind you, take the wrong one
of two lying together, and sweep up whatever you were standing over.

The tile is a **circle**, not a square. Turning is in 45-degree steps, and a
square tile would give a diagonal a longer reach than a cardinal one for no
reason a player could ever hear. A thing's own footprint counts toward the
overlap, so a bicycle is in reach from further off than a match — you reach for
the near edge of a thing, not for the middle of it.

Putting something down follows the same rule (`place_down`), or the pair does
not work: a thing dropped underfoot would be a thing you had to step back from
before you could take it again.

## Two ways of sensing a place

They are different questions and they have different shapes.

The **camera** (`G` + arrows) asks *what is at this point*, one point per press,
and plays the answer where it is. `do_peek` answers it.

The **spire** (shift + arrows) asks *what is along this line*. One press sweeps
outward from the player to the see range, collecting what it passes with how
far out each was, and stops at the first thing that blocks it.
`do_look` answers it, in one packet, because twenty round trips to walk a line
would be twenty chances to be out of date.

The spire was a stepped cursor for a while, on a note in this file claiming
that is how SimpleFighter's spier works. It is not: `spy()` there takes a
direction, walks it, and speaks the lot. The sweep is the right model because
it is what looking *is* — you do not move your eyes a metre at a time, you look
one way and take in the line. It steps in quarter metres so a 0.4 m wall cannot
be strided over; distances are still spoken in whole metres.

## Menus the server builds

`ACT_MENU_ASK` asks for a menu by name; the server answers with `ACT_MENU`
carrying an intro and `label|id` lines. Generic, from Vengeance of the Mocking
Jay's `server_menu`, so a new server-driven menu costs no new packet.

Two things use it. **Enter on a person** opens what you can do with them —
built from that person's JSON, so a menu never offers what they cannot do — and
the choice comes back as `ACT_MENU_PICK` for the server to act on. The
**builder** is the other, and the reason for the mechanism: **which statements a map
can contain is the map format's business, and the server owns the parser.**
`BUILDABLE_MENU` in `gs_builder.nvgt` is the one list, and each entry carries
what the client must ask for — the shape of the area, which sound palette to
audition, which prompts to type. The client drives that description; it knows
what a palette *is* (it owns the sounds, and only it can say which surfaces the
game can actually play) but not which types want one.

## Asking the world something

A key that needs an answer before it can show anything **asks, and returns**.
It never waits. `game_loop.nvgt` records what was asked for (`ask_for`), and
`service_pending_answer()` — one call an iteration, right after the world is
pumped — opens the screen when the answer lands. The bag, both trackable
menus, who-is-nearby and trading all work this way.

This is Vengeance of the Mocking Jay's shape: its client sends
`{"action":"inventory"}` and does nothing else, and the *packet handler* for
the reply syncs the list and opens the screen. Nothing anywhere guesses how
long a round trip takes.

The version that asked and then spun for a fixed number of iterations was
wrong twice over: on anyone else's server it opened a bag that was empty or
one edit stale, and it froze the whole client — footsteps, other people,
everything — for as long as it waited. The three-second patience in
`ANSWER_PATIENCE_TICKS` is not a wait; it is how long before the client admits
the answer is not coming and says so.

## Things the server does on a clock

`poll()` runs these per tick alongside the simulation, and they are the reason
the server is not purely reactive:

| Every | What |
|---|---|
| tick | movement, physics, what is underfoot, riding, the body, cooking, fires |
| 700 ms per follower | the tracked thing's position (`step_tracking`), and arrival |
| 30 s after connect | drop peers that never signed in (`drop_silent_peers`) |
| 60 s | `persist_all()` — every player who is playing |

The last two are taken from the reference server's run loop. A peer that opens
a socket and says nothing otherwise holds a connection slot for ever, and a
world only written when somebody signs out loses an evening to a power cut.
`persist_all` wraps each player's save separately, because one account with a
bad file used to abort the whole sweep and silently unsave everyone after it.

## A round trip

1. The player presses Up. `game_loop.nvgt` sees it, checks the step cadence so
   it does not ask faster than the server will answer, and calls
   `link.move(1, 0, running)`.
2. `session_intents` sends `{"action":"move", ...}` on the intent channel
   (unreliable; a lost step is superseded by the next).
3. `game_server.on_message` dispatches to `do_move` in `gs_movement`, which
   checks cadence, posture, injury, and the world's collision, moves the
   player, and sends a **state** packet: position, surface, place name, how
   far they travelled, what they hit.
4. `session.on_message` stores it; `drain_session()` in `game_loop` reads the
   session once per iteration and plays a footstep on that surface, or a bump
   from where the wall is, and says the place name if it changed.

Every verb is that shape. Things that need to be *heard* rather than said
travel as flags on a state packet (`landed`, `seated`, `falling`) or as a
`sound` field on a notice; the client resolves the logical name to a file.

### Channels

| Channel | Use | Delivery |
|---|---|---|
| control | handshake, auth | reliable |
| intent | move, ride controls | unreliable, superseded fast |
| snapshot | peer positions, and the ride's own state | unreliable |
| event | everything else: notices, chat, hands, riding events, and the player's own state | reliable |

The player's own state packet is an event, not a snapshot, and the difference
is whether anything will say the same thing again unasked. The peer list will,
at 20 Hz; this one is sent when something happens and nothing follows it, so a
lost one is never corrected.

A pedal tap is an event, not an intent: it must arrive. Held ride controls
are intents, re-sent while held so a lost "released" cannot leave the brake on.

## Authority and persistence

- `connected_player` (server) is the truth: position, hands, health, posture,
  what is being dragged, the bike. `client_player` holds only what the ears
  need (footstep distance, what was last announced).
- Accounts are one encrypted record each in `server/players/`, written on
  disconnect. Empty fields are written as `-`: `string::split` drops empty
  fields, so a blank field would shift every later one.
- Nothing the client sends is trusted beyond "I would like to". Gathering
  checks the server's own hands, not a flag; mounting checks the server's own
  posture; prices are never sent by the client.
- **Staff is decided by the server's own build, never by the client.** Anyone
  signed in to a server running from source is staff *for that session*
  (`dev_admin`, granted in `admit`). It is never written into the account, so
  a developer's account carries no rank onto anybody else's compiled server.
  `server/admins.txt` is the persistent, deliberate route, and the one that
  makes a fresh server recoverable.
- Passwords never cross the wire. The client keeps a salted hash and answers
  a challenge with it (`gs_session`).

## Sound

**The rule for sounds a player makes:** the one who made it hears it as
themselves -- not positioned (`audio.play_own`) -- and everyone else in
earshot hears it in 3D, at the place it happened (`ACT_HEARD`, played with
`audio.play_at`). The server sends both halves (`body_sound`,
`heard_by_others`, `heard_at`). Walls are the exception: a bump is the wall,
so even the bumper hears it from the wall. Other players' footsteps are not
events: the client derives them from the peer snapshots and plays them at the
interpolated position on that player's surface.

All client audio goes through `world_audio` (`audio.play_at`, `play_here`,
`play_ui`, `loop_at`, `loop_here`), which is NVGT's bundled `sound_pool` with
our naming on top. The pool simulates the listener — position *and heading*,
so turning moves the sound field — positions each sound through the engine's
3D path (HRTF when the player has it on; a setting, never a mandate), and
frees finished one-shots. Ambience boxes from the map are looping sounds with
ranges, so a room's tone is around you inside and heard from the doorway
outside. The engine's own listener stays at the origin.

**Music is the one exception to all of that.** It is not in the world, it is
over it: one plain `sound` on the music mixer (`music.nvgt`), unpositioned,
unaffected by heading, never through the pool. The map names a track for
itself and any number of `music_zone` boxes with tracks of their own; walking
out of a zone and back in resumes that track where it left off rather than
restarting it.

**Fires are heard from a list, not from events.** The server broadcasts every
fire alight whenever that list changes, and `fire_audio.nvgt` makes every
sound out of the difference between the list that arrived and the one before
it: appeared is struck and burns, turned low settles, gone goes out. An event
you were out of range for is one you never get; a list is simply true, so a
fire lit an hour ago sounds right to somebody who has only just walked up.

Call sites name a *logical* sound — `tiles/gravel`, `items/get/pan` — and
`sounds.nvgt` picks a variant and an extension. Per-thing names fall back to
the generic set (`items/get`) rather than to silence. Anything heard often
has at least four variants.

Speech goes through `say(text, priority)` in `output.nvgt`, never `speak()`
directly, so a key press always interrupts and passing remarks never talk
over an answer.

## Data, not code

The map (`server/map/*.map`) is a text file in a verb-first, space-separated
syntax; the item kinds (`server/items/*.json`) and the people
(`server/npcs/*.json`) are one JSON file each — so two authors adding two
things touch two files and never collide, and one file that will not parse is
one broken thing rather than a broken world.

Items are *affordances* (`containing`, `heatable`, `rideable`), not types:
cooking asks for a heatable container, not a list of pans. Adding a surface is
a folder of sounds; adding a recipe, an item or a person is one file.

## Adding a system

1. Decide what the server owns. Put the state on `connected_player` (or a
   registry like `items`), the verb in the right `gs_*.nvgt`, and the
   dispatch line in `game_server.on_message`. Persist in `accounts.nvgt` if it
   should survive a sign-out.
2. Add the action name to `shared/net_protocol.nvgt` and a one-line sender to
   `session_intents.nvgt`.
3. Bind a key in `game_loop.nvgt` and handle the answer in `drain_session()`
   or via a notice with a sound.
4. Write `tests/smoke_<system>.nvgt`: a real `game_server` and a real
   `session` over the loopback, waiting on ticks.
5. Document it for players in `dist/readme.txt` and both changelogs, and the
   key in `aidocks/02`.

## Testing

`python tools/run_tests.py` runs every `tests/smoke_*.nvgt`. Each is a script
that starts a server, connects a session, drives it, and prints `ALL PASS`.
They are headless: no sound device, no screen reader. What they cannot check
— that a thing *sounds* right — is the part that has to be listened to, and
"it compiles" is not testing.
