# Changelog

Newest first. Player-facing wording lives in
[`dist/changelog.txt`](dist/changelog.txt); this file is for developers and
names systems and files.

---

## Unreleased

### Options save feedback

`Screens.OptionsForm` ignored the result of `SettingsStore.Save()` and always
said "Options saved." A save fails when the settings file cannot be opened with
the current key, when the folder is read-only, or when the write itself fails,
and the player then lost the change at exit with no warning. The screen now says
so, in the same shape the update toggle and the typing-sound toggle already use.
`Screens.OptionsSavedMessage` keeps the sentence in one place and the options
save feedback checks in `tests/OpenWorld.Tests` cover it against a real failed
save rather than a stand-in.

### Bicycle audio

The client plays the existing mount, pedal, wheel, freewheel, brake and
crash recordings from server-confirmed riding state. A stopped bike has no
wheel loop, and dismounting, falling or disconnecting clears the loops.

### Animal locator and pet care

A speaks nearby animal condition and relative direction while you walk.
Shift+A picks an animal to track, Q strafes left, and Alt+P opens pet care.
Dogs drink from water placed on the ground or from a fountain. Roaming
pets can find water and visit the baker while their owners are offline.

### Developer desk

Alt+D opens the form-based developer desk. The Developer role can edit
the world, switch gameplay systems and keys live, create maps, and preview
authored JSON or map line edits. Login and the recovery chord stay on.

### Hot server activities

F12 is a generic player activity board. Branches, check-ins, hand-ins,
reward rules and cooldowns are interpreted on the server. Staff can build
and preview activities from F8 and publish them without restarting.
Host-side catalog edits also reload live. Players on an updated route return to their start and receive half pay.
Invalid catalogs never replace a working one.

### In-world live editor

Open the live editor from F8. Preview and commit changes to item details,
NPC dialogue, recipes, survival tuning and map additions without rejoining.
Saved edits apply in memory only after the file replacement succeeds.
Conflicting previews expire, and edits cannot put a wall on a live player.

### Help desk and staff ranks

F11 opens private tickets, including persisted replies and a staff inbox.
Wayfinders handle tickets, Worldwrights also edit the world, and Keystones
can assign ranks. Existing stored administrators map to Keystone. The local
builder grant is restricted to the in-process game, never a network peer.

### Weather and seasons

A persistent four-season calendar brings wind, rain and snow. The roof
regions crossfade from outdoor rain to the existing roof recording. Rain
soaks exposed players and fills low spots, which dry after storms. Running
into a puddle can cause a brief slip and fall. Snow builds up outside and
slows walking, running and riding without replacing native bodies of water.
F10 reports the season, conditions, shelter and upcoming weather.

### Adopt a dog

Milo, Poppy and Finn can be adopted in person. F9 gives the owner
care, directions, follow, stay, home, grooming, fetch and bowl controls.
The dog physically follows and fetches, autonomously uses stocked bowls,
and rests at its home nook. Ownership, needs, bond and supplies survive
sign-out. The existing whistle calls your own pet. No added audio.

### Eastgate talks around you

Three pairs follow authored routes and talk in turn. Speech uses the
existing screen reader, with names and distance bands. Ambient lines are
heard individually by distance and wall blockage, are split at readable
clause boundaries, and stop when a listener leaves earshot. Direct NPC
talk uses the same prefix. A face-on approach can trigger a greeting,
and an NPC in a bike's path can shout before impact. No added audio.

### Eastgate University and doctor work

After assistant training and one hospital shift, borrow an anatomy book,
read and review its four sections, and pass an eight-question exam. Pick up
the physical diploma on campus and carry it to hospital reception. The
credential unlocks three paid doctor cases with physical items, recorded
findings, treatment decisions and patient follow-up.

### Eastgate work journal

J opens paid courier and hospital helper boards. Five package routes have
separate dispatch, deliveries and sign-off; cargo counts toward carrying
weight. Orderly Darya walks new helpers to Nurse Roya for mannequin
practice. Induction gates four shifts with named doctors and patients. Go to each
station, take the requested supply in your right hand, and deliver or use it
in person. Doctors perform the medical work. The extended account record
saves assignments, bonded supplies, pay and career progression together.
Legacy gathering jobs and injury intake remain separate. No new audio.

### Animals and the Eastgate fountain

The plaza dog, park deer and rabbit, and pond boar move and look for water.
F7 gives directions and opens care actions. Offer food or water from your
hands or bag. Animals can be hurt by impact; some flee and others defend
themselves. The whistle can call a reachable dog, and the small Eastgate
plaza fountain gives thirsty animals a new water source. Existing audio
is reused, and animal state runs on the game clock.

### Windows releases

Tagged releases build a per-user Windows installer. The main menu can check
for a verified update and install it when you exit. Private release downloads
use the official GitHub CLI sign-in. No user data ships in the installer.

The game is now called **Miropia**. Executable names,
repository paths and existing saves are unchanged.

### Eastgate city and hospital

Follow the road east from the starting house to Eastgate Main Street. The
city has a market, library, city hall, transit stop, park and civic plaza. The plaza faces the
main doors of Eastgate General Hospital; the emergency doors are on its
west side. The ground-floor hospital has staffed reception and triage,
outpatient and imaging rooms, treatment and recovery wards. The pharmacy
sells health pills and ready-made fracture supports. Eastgate Market supplies
the cheaper crafting route. A health pill restores up to ten percent of full
health without mending fractures. The rooms do not add automatic healing.
Existing saves and the starting spawn use the same coordinates.

### Arm and rib fractures

A very hard landing can fracture an arm and weaken throws. Hard lateral
bike crashes can fracture ribs and slow running, but you can still walk.
Health status names both injuries. They mend on their own, or in roughly
30 seconds with the matching arm splint or rib support. Eastgate Hospital
pharmacy sells both, and the recipe book offers cheaper crafting.

### Loose-item physics

Loose footballs roll when walked into; crates and sacks can be shoved,
with the heavier crate taking more force. Running into a crate or sack can
trip you. Stepping onto a football takes your balance away. Tap three
different arrows within four seconds to stay up, or you fall and briefly
need to get back to your feet. Eggs still break under sustained pressure.
Moved items can be picked up at their new tile; dragged items still follow
your hands. Existing sounds are reused. Large fixtures are unchanged.

### Saved landmarks

F6 saves your current spot under a private name. Pick any saved landmark to
hear straight-line distance, relative direction and elevation, or remove it
from the same menu. Marks stay with your account. They don't teleport you,
choose a route or change ordinary following.

### Whistle

Eastgate Market sells a whistle. Hold it and press Space to play one real
metal whistle blast. The sound is positional and has no other gameplay effect.

### NPC injury and hospital care

A hard bike or flying-item hit can injure an NPC. The person responsible
carries them to Eastgate General reception and pays 12 in-game coins.
Patients can be admitted without cash; the unpaid bill is saved and can be
settled later at reception. Use Enter with free hands to carry a patient,
Enter at reception for intake, and H to hear outstanding care obligations.
Ordinary walking bumps don't injure people.

### Jolt physics

A new `OpenWorld.Physics` project (JoltPhysicsSharp 2.18.6, MIT) simulates
the continuous world against colliders rebuilt from the live areas; tiles
stay authoritative on the wire and in saves.

- Thrown items are real ballistics: mass sets launch speed from one arm
  effort; arcs, wall bounces, roll and rest are simulated. Bouncy things
  rebound; grass and sand grab rolling balls; concrete does not.
- Kicks: `use` near a loose ball in your front cone launches it low and
  hard. `use` with a ball in hand throws it. Delete drops from the bag.
- Thrown and kicked things bounce off people (players and NPCs stand in
  the simulation as capsules) and both sides are told.
- Bikes ride as bodies: glancing wall hits slide, crashes are judged by
  closing speed along the contact normal, ledges drop bike and rider.
  The measured speed and gs_body harm constants are unchanged.
- Jumps on the move carry momentum; walking off an edge is a real fall
  instead of an instant step down. Landing harm constants are verbatim.
- Impact sounds are heard at their simulated times, so bounces close up
  and decay naturally. The ball uses the approved CC0 football impact
  (see `client/sounds/ATTRIBUTION.md`).
- Walking is continuous now: a move packet is intent, the body
  accelerates to the old cadences (2 and 3 m/s) and eases out. A tap is
  still exactly one tile. Walls met squarely stop you with the usual
  announcement; met shallowly, you slide along them. Catching a low rise
  at a run trips you; at a walk you just step up. Out-of-body teleports
  (blackouts, spawns, test moves) go through `TeleportPlayer` so the
  walking body can never pull you back.
- NPCs and other players are solid while walking. A body bump uses
  the existing standard wall bump sound, without naming the person or
  dealing damage. NPC schedules wait if a person occupies the next tile.
- Near-head-on wall bumps cost health, and repeated bumps can fracture
  the skull. The game reuses the bone-break sound and six-minute healing
  cadence. Glancing wall contact does not hurt.
- Craft a leg brace (wood and a sack) or head support (clay and a sack).
  Using one on the matching fracture reduces the remaining mending time to
  30 seconds without restoring health. Untreated fractures still mend on
  their own. Only accounts with the admin rank can use `/heal` or `/bone`.

### Learn the sounds and recipe book

- Learn the sounds is in the main menu and the in-world controls menu.
  Browse the loaded cues by category, hear what they mean, and play one
  preview at a time. No new sound assets were added.
- E opens the recipe book, including recipes you cannot make yet, with
  required, in-bag and missing counts. You can craft a ready recipe from
  its entry. Two-handed recipes still work with T. On older servers E
  can still show the ready recipes those servers send.

### Map music

The client now uses the map’s default and zone tracks. Same-track transitions
update level and pitch without a restart, and leaving a track preserves its
position for the session. No default track was added to the starting map.

### Language chat

F5 selects the live language channel and the client restores the saved choice
on sign-in. Added a Persian channel and whole-text-element clipping.

### Held item saves

Account saves now include left and right held items, held container
contents and cooking progress. Older accounts without this field still
load. Joining reports restored items in the welcome announcement.

### Current controls

Replaced a single stale help announcement with short topics for the
current C# controls; the long manual now points players to this menu.

### Fire fuel and cooking

Feeding a fire now reads the held item’s `burns.for` duration and leaves
other items alone. A fire that is still lit counts as a nearby cooking
source on the same floor.

### NPC recognition

Talk and gifts now update bounded, per-account NPC memories, with optional
dialogue for a returning visitor and for a past gift. Older accounts simply
start with no memories.

### Menu speech

Menu openings now send their context and first choice as one screen-reader
utterance instead of two interrupting responses.

### Fire audio

Fire snapshots now carry stable IDs, burn stages and per-listener wall
blockage. The client keeps the loop in place while blockage changes and
plays ignition and burnout only on the server’s actual events.

### World sound

The client now loads ambience regions sent in the world packet, starts loops
from the listener or the nearest edge, and clears them on session exit.

### Engine migration (NVGT/AngelScript -> C#)

**The game is being rewritten in C# on a custom engine.** Phases 1-2 of
`MIGRATION.md` are in: a dependency-free engine core (`src/OpenWorld.Engine`:
drift-free 60 Hz tick, stereo spatializer, speech priorities, mixer bank,
sound library, accessible menus, input-mode stack) and the OWV1 sound vault
(AES-256-GCM per entry, PBKDF2-HMAC-SHA256, authenticated -- replacing the
AES-CBC + base64 + reverse + sprinkle stack in `shared/secure_store.nvgt`).

**Sound backend is now FMOD** (`src/OpenWorld.Backends/FmodBackend.cs`, via
the FmodAudio wrapper, github.com/sunkin351/FmodAudio), replacing the Phase 2
NAudio backend, which is deleted. True 3D positioning, per-channel low-pass
occlusion and channel groups mirroring the mixer tree are FMOD's; our
Spatializer still computes pan/gain/cutoff so tested behaviour is what FMOD
is told to play. FMOD's licence forbids redistributing its native binaries:
releases must place `fmod.dll`/`libfmod.so` beside the game (from
fmod.com/download), and `FmodBackend.Available` + a recording-backend
fallback keep the game runnable without them. `IAudioVoice` gained
`SetSourcePosition` and `IAudioBackend` gained `SetListener`/`Update` for
true-3D backends; `WorldAudio` forwards both.

**Speech backend is now Prism** (`src/OpenWorld.Backends/PrismSpeechSink.cs`,
via Refractor, github.com/trypsynth/refractor, wrapping
github.com/ethindp/prism), replacing the process-per-utterance sink as the
primary. `CreateBest` puts a running screen reader (NVDA/JAWS/VoiceOver/
Orca) first in the player's own voice and braille, with SAPI/OneCore/
AVSpeech/speech-dispatcher behind it; `Output()` speaks and brailles
together. `ProcessSpeechSink` stays as the fallback when Prism cannot
start. Not yet compile-verified in the migration sandbox (NuGet/SDK
unreachable there); all C# files parse clean and the dependency-free
engine tests remain the gate. See `MIGRATION.md` Phase 2.

**The server is C# now** (`src/OpenWorld.Server`, Phase 3). World/map/
doors/items/NPCs/accounts ported with data formats unchanged (the same
`starting.map`, item and NPC JSON, and `.plinfo` record layout load
as-is). Transport is LiteNetLib UDP with an encrypted session —
ephemeral P-256 ECDH, HKDF-SHA256 per-direction keys, AES-256-GCM per
packet, 64-packet replay window — and the account key is read from
`OPENWORLD_DATA_KEY`, never from a committed file. Snapshots are 20 Hz
with per-listener occlusion; movement keeps the tap/hold cadences.
Cooking/riding/crafting/fire/survival verbs are the Phase 6 parity
sweep and currently answer that the server does not know them yet.


### New features

**The builder can take a line back.** It could only ever append, so a wall put
in the wrong place was permanent from inside the world -- the only remedy was
leaving, editing `starting.map` by hand, and starting the server again.
"Undo the last line built" cuts the line from the file and reads the map again
over an emptied world (`world::clear`, `map_loader::reset`, `reload_world`),
because a statement cannot be run backwards: `apply()` only ever adds, and a
tile laid over another wins by being later rather than by replacing it. Reading
the file again is the same rule the builder already runs on -- the parser
decides what the world is.

Only lines the builder itself appended this run can be taken back, so undo can
never eat a hand-written line or a comment, and the file's last line is checked
against what we think we wrote before anything is cut. Loose items are left
exactly where they lie: clearing them would destroy what players had dropped,
and placing the map's items again would resurrect every one already picked up,
so an item the builder placed is lifted by its own id instead.

### Fixed

**A jump landed on the tick you pressed it.** Height moves a whole tile at a
time, so for the first eight ticks of a jump the accumulator has not reached one
and your height is still exactly the floor's -- and `z <= floor` was therefore
true immediately. You heard a jump and a landing together and never left the
ground. Rising and falling are different states and only one can end in a
landing; the vertical speed knows which from the first tick.

**Dropping twice from the bag crashed the client** ("call stack size 8"). The
list shrinks under the cursor and `pos` was never clamped, so the next key that
read `bag[pos]` indexed off the end. Clamped where the list changes rather than
at each of the four call sites, and the item now under the cursor is announced,
because the thing that was there has gone.

**The bathroom floor was silent.** The map named the surface `tile` and there is
no `tiles/tile` -- 45 surfaces are imported and that is not one of them, so every
step in there played nothing. It is `linoleum` now, which exists and is a
bathroom floor.

**The bag's cursor played the wrong sound.** `ui/invposchange` was imported on
the strength of its name; in the library it came from it is the sound of
*reordering* a list with alt and shift, which this bag does not do. Browsing
sounded like rearranging. It is `ui/menuclick` now, like every other list.

**Tracked things are announced in fewer words.** `calculate_x_y_string3d` says
"in front and a ways off to the left", and a tracking list is five of those in a
row -- what you are listening for is the difference between one line and the
next, and it was buried. Eight sectors, one or two words each, off the same
integer heading the legs use. Height is said only when it differs.

### Sound

**Connecting, arriving and leaving are heard.** `ui/welcome` when the world
takes over from the menu, `ui/online` and `ui/offline` when somebody else
arrives or goes, and `ui/lost_connection` -- not `ui/offline` -- when the line
drops, because those are different events and telling them apart without
listening to the words is most of what a cue is for.

**Chat has sounds.** Open, sent, closed, and one on arrival. Private messages
already had theirs, so the two were indistinguishable until the words got going.

**Buffer position is panned and pitched**, leftmost hard left and low, rightmost
hard right and high. Taken from Vengeance of the Mocking Jay, and it is the
answer to non-negotiable 7: never say "three of seven", but do not leave the
player counting either. `ui/buffernav` now marks moving *between* buffers, which
is what its name says and what the reference uses it for.

**Twelve unreachable sound files removed** (`player/hithead`, `pain`, `vomit`,
`eatmeat`, `mendstart`, the box and bag opens). `player/sleep` and `player/snore`
are kept for the sleep system.

**Taking a resource says nothing** (`do_gather` in `gs_hands.nvgt`). "You take
some dirt. You have 1." was three things you either already knew or had not
asked for: you pressed the key, the sound says what you got, and how many you
hold is what the bag is for. Digging a dozen times running was a dozen sentences
read over each other. Every *refusal* still speaks -- that asymmetry is the
point, because silence on failure is what makes a key indistinguishable from one
that is not bound. Item pickup was already silent.

**A jump refused for a broken leg no longer plays the jump sound**
(`game_loop.nvgt`). Your own audio is not gated on the network, which is why a
jump is heard the instant you press it -- but predicting is not guessing, and
the client already knows the two things that make the server refuse one. It was
asserting something it had every reason to know was false, and then being
corrected. The intent still goes, so the server stays the one that decides and
the one that explains; it just is not heard as a jump. The in-air flag is not
set either, so a refused jump no longer blocks the next one for ninety ticks.

**A second arrow pressed while one is held no longer knocks you sideways**
(`game_loop.nvgt`). The tap branch sent only the axis that had been freshly
pressed, so holding up and pressing right stepped you due right and then carried
on north -- the press appeared to do nothing but knock you off course once. Up
and down are forward and back and left and right are strafe, so pressing one
while holding the other means both: the tap now carries whatever else is held
and goes exactly where the hold is about to take you.

**Map statements are `x1 y1 x2 y2 z1 z2`** -- the footprint first, then how far
up it goes. The x and y values belong together because that is the shape a
person holds in their head: a room is a floor you can walk, and its height comes
after. `map_box::read` reorders on the way in, the builder writes the new order,
and the shipped map parses to an identical world (41 statements, no problems,
both doors opening across their whole width).

**Food that is catching no longer plays a cigar.** `cooking/smoke` was imported
on the strength of its name; the file is somebody drawing on a cigar. Burning
food plays `fire/burn`, the sound is gone from the tree, and the import table
says why so it is not picked up again.

### New features

**`/heal [player]`** -- staff only, back to full health with bones mended and
any knock-down cleared. A companion to the `/bone` that already existed rather
than a replacement: `/bone` mends the break and leaves you as hurt as you were,
which is what you want when testing how a broken leg walks.

---


### The world is measured in whole units of fifty centimetres

**Every world coordinate is now an integer** (`shared/units.nvgt`). One unit is
50 cm: x 5 is 250 cm, x 6 is 300 cm, and there is nothing in between. Positions,
dimensions, distances, item sizes, NPC schedules and every number in a map file
are whole units. Metres survive in exactly one place on each side -- the audio
boundary in `client/includes/world_audio.nvgt`, which converts on the way in --
and in rates and durations, which are not coordinates.

**This is the fix for the wall, door and doorway problems, not a change
alongside them.** All of them came from one decision: real-valued metres plus a
body with a radius of 0.3 m.

- A door 1.5 m wide left 0.9 m a body could occupy -- one lane at a 0.75 m
  stride. A body is now one tile with no radius, so a door three units wide is
  three walkable tiles by construction. `try_move` has no clearance parameter
  and no doorway special case, because there is no rule left to relax.
- A doorway had to be inflated by half a stride on each side or a stride could
  straddle it and miss it, which made the floor either side of every door
  announce itself as a threshold. A stride is one tile now, so nothing can be
  stepped over, `DOORWAY_APPROACH` is gone, and a doorway covers exactly the
  door's own tiles.
- `MAX_BORDER`, the fudge correcting `coordinate_map`'s hardcoded `+1` tile
  border, is deleted. The engine is tile-based; feeding it tiles makes its
  semantics correct rather than in need of correction.

**A door's solid, its opening and its doorway are the same tiles**
(`doors.nvgt`), read off the same six numbers. `door::set_bounds` moves all
three together, so a door that is moved or resized cannot leave its threshold
behind. The loader now walks *every tile of every opening* at load and names any
door whose opening is partly blocked -- the old check probed the centre, which
is exactly how a three-wide door with two blocked lanes passed.

**Every map begins with `general <surface> <name...>`**, the map's own zone.
Where you are is decided in one place, most specific first: an actual door's
doorway, then a staircase, then the nearest solid thing within a tile, then a
zone, then the general zone. A doorway exists only where a door was declared.

Doors are also excluded from the "nearest solid thing" answer, so the tile of
ordinary floor in front of a shut door is the room and not `the bedroom door`.
Bumping one still names the door.

**Continuous motion across a discrete world** (`travel` in `shared/units.nvgt`).
Speed is a rate and stays real; position is a tile and stays whole; `travel`
holds the difference and moves a whole tile when enough of them add up. Used by
falling, sliding, riding, rolling, jumping and NPC walking. Without it,
`z += vz * TICK_SECONDS` on an integer truncated, and a fall dropped a whole
tile every tick -- about thirty times too fast.

`heading_dx` / `heading_dy` / `heading_towards` in `shared/movement.nvgt` answer
"which tile is that way" with integer arithmetic and no trigonometry.

### Sizing and weight settings

**A Values tab** in the options screen, with **Sizing Metric** (metres,
centimetres, feet and inches, coordinate units) and **Weight Metric**
(kilograms, pounds). Persisted like every other preference.

They change how a measurement is *said* and nothing else (`shared/measure.nvgt`).
The world is whole units whichever is chosen and a weight is kilograms whichever
is chosen; the conversion happens at the moment of speaking. Wired into the
distance announcements, the camera sweep readout, the builder's marked-area
description, and the bag listing -- which now gives each item's weight, the one
thing about carrying that no footstep can tell you.

### The heartbeat, and a thousand health

**Health runs to 1000** (`HEALTH_MAX`), with every damage figure scaled with it,
so the game is exactly as survivable as it was. What the bigger number buys is
resolution for the heartbeat.

**Below half health you hear your own pulse**, and it quickens as you get worse
-- twenty seconds apart at half, half a second apart at a twentieth, clamped
there. Taken from Vengeance of the Mocking Jay, which has the right idea: the
*rate* is the readout. Nothing is said and nothing is counted. Heard by you
alone, because a heartbeat is not something the room can hear and broadcasting
it would give away a hurt player's position.

### The world dulls when you fall, and closes when you black out

**A low pass across everything happening in the world**
(`client/includes/world_filter.nvgt`), whose cutoff moves with what is happening
to you. Also from the reference, which sweeps 22 kHz to 400 Hz over the five
seconds a dying body falls. Two changes:

- It sweeps in **octaves**, not hertz. Linear from 22000 spends half the sweep
  between 22 kHz and 11 kHz -- one octave, almost none of it audible -- and
  crams five octaves into the rest. Frequency is heard logarithmically, so the
  muffling now comes on evenly.
- It lives on a new **`world` mixer** between master and sfx/ambience, not on
  master. Music and the interface are outside it: a menu you cannot hear
  properly is a menu you cannot use, and the moment you most need the interface
  is the moment you are blacking out.

### Fixed

- Falling could not move an integer height, so a fall reached the ground in two
  ticks. Now accumulated through `travel`.
- The bag list briefly carried display names in the field every lookup keys off,
  which read correctly and silently broke taking things out of the bag.
- `do_look` and `do_peek` walked in fractional steps that truncated to nothing.
- Fires built a lopsided heat box from a 0.9 m radius: you could cook over one
  from the west and not from the east.

### Testing

37 suites, all passing. `smoke_values.nvgt` is new and covers the measurement
settings, the heartbeat curve and the damage scaling. `smoke_reach.nvgt`'s lane
test now asserts what the grid makes true by construction. `smoke_walk.nvgt`
models tile stepping rather than the continuous walk the game no longer does.

---


### New features

**Stepping off a moving bicycle is not refused** (`bail_out` in
`gs_riding.nvgt`, `step_sliding` in `gs_body.nvgt`, `item_catalogue::roll` /
`step_rolling`). You leave carrying the speed you had, the ground takes it back
off you over a distance, and the bicycle goes on without you.

The numbers are measured rather than invented. A human body on dry asphalt has
a coefficient of friction of about 0.6, so it sheds speed at roughly 0.6 g; a
two-wheeler down on its side is measured nearer 0.5 g, because rubber and
painted metal slide more easily than skin and cloth. The bicycle therefore
outruns the rider it just threw, which is what coming off one looks like from
outside. Measured in the test: off at 11.45 m/s, the rider slid 11.4 m against
a predicted 11.1, and the bike rolled 14.8 against a predicted 13.4 plus its
head start.

How long you are down is `v / a` rather than a constant, plus the time to pick
yourself up. Damage scales with the speed you were carrying, and hitting
something while still sliding hurts again on top.

Three bugs surfaced building it, all of the same shape -- a thing colliding
with something it should not:

- The bicycle was dropped on the spot the rider still occupied, so the first
  step of the slide hit the bike they had just left and nobody went anywhere.
  They part company first now, the bike carrying on ahead or the rider going
  backwards, and if neither has room you simply kept hold of it.
- A body sliding on the ground was stopped dead by any loose thing in its path.
  `try_move` gained `pass_through`, and a slide passes `AREA_ITEM`: you skid
  past the things lying about, and are still stopped by walls.
- **A rolling thing collided with its own collision box.** A solid item has its
  area in the coordinate map at its own position, so asking whether it could
  move found itself in the way. A bicycle thrown down the road travelled a
  third of a metre. It is unframed for the length of the question.

### Changed

**A bicycle is a thing in the world, and never a row in a bag** (`item_kind::
pocketable` in `items.nvgt`). Size answers this, the same number that already
decides whether you walk into a thing or over it: anything at or above
`STEP_OVER_HEIGHT` cannot be pocketed. A bicycle does not go in a rucksack
because a bicycle is a metre tall, and the same sentence covers a crate and
anything anybody adds later.

A `bulky` flag once did this and was removed for making one rule into two with
no way to tell which applied. Size is not that -- it is one number that already
decides two other things, and a player who has walked into a thing has been
told what sort of thing it is.

- Picking one up puts it in a **hand**, and can be refused for want of one --
  the only pickup that can fail, and for a reason the player understands.
- A double tap on that hand key sets it down where it can stand, through
  `place_down`, rather than pocketing it. That is how a bicycle is left
  somewhere; there is no separate verb for it.
- Getting off one puts it in a free hand, or sets it down. Never the bag.
- `/give` refuses it, and says why.

`place_down` now searches outward in rings as well as around. A bicycle wants
better than a metre of clear ground, which is more than a stride, so a single
ring of eight points could be entirely blocked by the last thing set down there
-- and putting yours down failed while there was obvious room two paces on. The
hand kept its bicycle and nothing said so, which is how two ended up in two
hands in a test.

**Actions with a sound are no longer also narrated.** Picking something up, sit-
ting down, standing up, dropping from the bag, taking something out of it and
putting it away all played a sound and then said what had just happened.
aidocks/01 is explicit that a thing with a physical sound is not narrated, and
the state that follows -- the bag, the posture, the hands packet -- is the rest
of the answer. What is kept is anything the player could not otherwise work
out: the count when gathering, what a recipe made, and why something was
refused.

### New features

**Weight in the hands slows you down** (`carry_extra_ticks` in
`shared/movement.nvgt`; `hands_weight` in `gs_hands.nvgt`). Every item file has
carried a `weight` in kilograms since they were written and nothing read it.
The two hands read it now: what they hold is summed, and past `CARRY_FREE_KG`
(3 kg) each step costs `CARRY_TICKS_PER_KG` more ticks, capped at
`CARRY_MAX_EXTRA_TICKS` so a load is never a full stop. A bicycle at 12 kg adds
18 ticks to a 15-tick step, which is roughly half pace and plainly audible.

The allowance is set so the things carried in a hand *to use* them cost nothing
-- a pot at 1.4, a pan at 1.2, a bottle at 0.55. Fetching a pot to the stove
should not be a chore. What it bites on is the things being *moved* rather than
used: a crate at 4, a bicycle at 12.

Additive rather than a multiplier, so it composes with the two paces and with a
broken leg: a bicycle costs the same 18 ticks whether you walk, run or limp,
which keeps running with a load faster than walking with one.

**The bag is exempt, deliberately.** It already holds a bicycle without comment,
and that abstraction is load-bearing -- it is what makes one destination for
everything the rule a player can hold in their head. Weighing the bag too would
quietly undo it and turn every gathering trip into arithmetic.

The rule lives in `shared/` and both halves run it, because a client asking
faster than the server will grant spends most of its intents being refused.
Only the number crosses: the item catalogue is never sent to a client, so
`hands_kg` rides on the state packet **and** on the hands packet -- the second
because a hand change sends no state, and the client would otherwise ask at the
old pace until it next moved.

The pace is the whole of the feedback: aidocks/01 forbids narrating what
already has a sound, and a slower footstep is one. A line is said only at the
two moments that could be missed, when it starts and when it stops, and `3`
mentions it because "is this slowing me down" is part of "what am I holding".

### Merged with the shower and the dirty/wet stats

Two people built a bathroom and a doorway mechanism at the same time. What
survived of each, and why:

**The map is theirs.** The shower, the towel and the `dirty`/`wet` stats are
built around its geometry, and nothing in the size or reach work depended on
the layout. Five things were left lying inside the new bathroom or inside its
east wall (`mug`, `book`, `pan`, `firestarter`, `match`) and have moved out to
the row east of the house, which the new sizes make matter: a solid thing
indoors is somewhere nobody can stand.

**The doorway mechanism is the generated one.** The other was two hand-written
`zone` statements plus a `describe` that matched the English words "doorway" or
"passage" in a zone's name. That is the trap `buffers.nvgt` already documents:
it puts every threshold in the world into the wrong branch the day anything is
translated, and it only covers the doors somebody remembered to name that way.
`AREA_DOORWAY` is set by the code that makes them, so it is true of all of them
and true in any language. The two hand-written zones are gone; the rooms reach
over their own thresholds instead, which is what keeps the floor underfoot the
room's rather than the map's.

**Reaching up survived, in a stricter form.** A towel hung two metres up wants
a jump, and that had been done by widening the plain radius to three metres
while airborne -- which also reached three metres behind you and through the
doorway. Height and direction are separate questions, so they get separate
answers: where the thing is stays exact (the tile one step ahead, faced) and
only how high you can reach changes when your feet leave the ground
(`ITEM_REACH_JUMPING`). The towel now needs you standing in front of it *and*
off the ground, which is a stricter thing to ask for than the radius was.

### Bug fixes found by the merge

**The bed was parked across the bedroom doorway.** It ran x 0.5 to 3.5 and the
door's gap is x 1.5 to 3, so the bedroom had no way out at all and what a player
heard was the bed every time they walked at the door. The map's own comment said
it was clear of the door. This is the first thing the new walkability check
caught, which is exactly what it is for -- the failure has no sound of its own.

**A new player ignored the map's `spawn` statement.** `stored_account` defaults
its position to 2, 1, and nothing ever overwrote it at registration, so `spawn`
was only ever read by blacking out. Moving the spawn in the map file moved where
you woke up after passing out and not where you began. `do_register` now places
a new account where the map says.

**The towel hint could never be read.** Its sign sat between 2.2 and 3 metres
up, and a sign is read by standing in it, so nobody could ever be inside one.

**Four suites were failing on the incoming map** (`smoke_camera`, `smoke_doors`,
`smoke_gather`, `smoke_ride`) and are updated for the new layout. `face()` in
`smoke_gather` now re-sends a turn until it lands: a turn is an intent, intents
are unreliable by design, and a test that sent one and walked off on the
assumption it arrived walked the wrong way about one run in ten.

### New features

**Things have a size, and it decides what happens to them** (`size` and
`crushes` blocks in `server/items/*.json`; `across`, `height`, `material`,
`crushes_into` on `item_kind` in `items.nvgt`). A kind says how far across it
is on the ground and how tall it stands, and those two numbers answer both of
the questions anything ever asked about a loose thing.

Anything at or above `STEP_OVER_HEIGHT` (0.2 m) is **solid**: `item_catalogue`
frames it into the coordinate map as it lands (`AREA_SOLID | AREA_ITEM`) and
unframes it when it is picked up, which is the doors' mechanism. So a dropped
bicycle is walked into, is named by the bump, warns the bike's radar, and is
reported by the camera as a thing rather than a wall -- with no list anywhere
of which items are solid, because "is it taller than a foot clears" is the
actual question. `move_to` carries the area with the thing, so a dragged crate
does not leave its collision behind in the last room.

Anything below that height is walked over, and some of it does not survive
that: a `crushes` block names what it becomes and how long a foot has to stay
on it. `step_underfoot` in `gs_movement.nvgt` accumulates contact per tick and
starts again after a gap longer than one poll, so walking straight over a match
is safe and standing on it is not. A match becomes a `broken_match`, a raw egg
a `broken_egg`.

`AREA_ITEM` is excluded from `blockage_between` (a bicycle is solid but is not
a panel, and was muffling whole rooms) and from `world::scan` (the places menu
lists places, not other people's dropped bicycles).

**Doorways are places, and every door gets one** (`AREA_DOORWAY`,
`world::add_doorway`, `world::doorway_at`, `map_loader::make_doorways`). The
strip of floor a door stands in is named after the rooms on either side of it,
sampled from the world rather than parsed out of the door's own name: "the
doorway of your bedroom" where one side is outside, "the doorway between your
bedroom and the bathroom" where both are rooms. `world::describe` answers with
it before it answers with the nearest solid, because standing in a doorway the
frame is half a metre away on both sides and the old answer was always "the
north wall".

One is generated for every door with no author effort, because a rule that has
to be remembered for every door in a city is a rule that will be missed. A
`doorway` map statement overrides it, and is in the builder's menu.

Deliberately **not** `AREA_ZONE`: a doorway has to beat the room for the name
without becoming the answer to what the floor is made of.

**The map loader reports rooms nobody fits in**
(`check_the_map_can_be_walked`, `measure_room` in `mapfile.nvgt`). Every zone
is probed a stride apart and every door is opened and measured; a room whose
clear floor is narrower than a stride, or a door whose gap is narrower than a
body, is reported by name alongside the parse errors. A map that parses is not
the same as a map that can be walked, and in this medium a room that cannot be
entered is indistinguishable from a door that is broken, which is
indistinguishable from a bug in walking.

**A bathroom**, off the bedroom through an interior door
(`server/map/starting.map`). Four metres by four, tiled, with a bath along the
far wall and a sink behind the door, and 2.4 metres of clear floor between the
door and the bath. Both zones now reach over their own doorways, so a threshold
is carpet or linoleum rather than a step of bare concrete inside the house.

### Changed

**Reaching for a thing is directional and exact**
(`item_catalogue::in_front_of`, `gs_hands::reachable_item`). Picking something
up, using what is here, and dragging all used a plain radius -- a metre and a
half in any direction for `pick_up` and `do_use`, half a metre for `do_drag`.
All three now ask one question: is the thing's footprint in the tile one step
ahead, in the direction faced. So you cannot take a thing behind you, cannot
take the wrong one of two lying together, and cannot sweep up whatever you
happen to be standing over.

The tile is a circle rather than a square because turning is in 45 degree
steps, and a square would give a diagonal a longer reach than a cardinal one
for no reason a player could ever hear. A thing's own size counts, so a bicycle
is in reach from further off than a match is -- you reach for the near edge of
a thing, not for the middle of it.

`do_drop` follows, through `place_down`: a thing put down lands in the tile in
front, or in whichever of the eight headings has room, and a solid thing with
nowhere to go is refused out loud rather than dropped where it would enclose
you. It leaves the bag only once somewhere has been found for it, so a refused
drop cannot destroy what it refused to place.

**Dragging is what you face, not what you stand on.** Sizes made the old rule
impossible to satisfy: the things worth dragging are the ones too big to carry,
and a thing too big to carry is tall enough to stop you a step short of it.

**People are stopped by walls** (`npc::step_to`; `npc_registry::advance_all`
takes the world). Both the schedule walk and the idle wander moved x and y
outright, so somebody on a route that crossed a building walked through it and
an idle one could drift through a closed door. A blocked step tries each axis
on its own, so somebody walking at a wall at an angle slides along it rather
than leaning on it for the rest of the day. `npc_at` also takes the caller's
radius, so you can no longer get a third of a metre closer to a person than to
a wall.

**The player's own state packet goes reliably** (`send_state` on `CH_EVENT`;
the ride's periodic one keeps `CH_SNAPSHOT`, as `send_ride_state`). aidocks/05
puts snapshots on the unreliable channel because they are superseded every
tick, which is true of the 20 Hz peer list and false of this one -- it is sent
when something happens and nothing sends another until the next thing happens,
so a lost one is never corrected. It surfaced as a test failing about one run
in five on standing up, with the spoken half of the answer arriving on the
event channel and the flag that went with it lost.

**Menus keep the world running** (`pump_the_world` in `input_modes.nvgt`,
called from `ow_menu::run`). Every menu reached from inside the world stopped
reading the socket for as long as it was open -- an ENet timeout waiting to
happen on somebody else's server, and a frozen world on your own, so a fire
stopped burning down and a pan stopped cooking while the trade menu was up.
aidocks/02 6b already said every form goes through one helper and there is no
second way; menus were the second way. `dialog_init` is now `pump_init` and the
hook moved out of `dialog.nvgt`, so menus and forms cannot end up with
different ideas of what "keep going" means. `screen_is_open()` and
`ow_menu::running` stop a menu packet resetting a screen already open.

**The grocer stocks what the readme said he did.** `water_bottle`, `juice_box`
and `tuna_can` existed as files and were unobtainable by any route, while
`dist/readme.txt` told players to drink a juice box and eat a tin of tuna.
`knife` and `lunchbox` are placed in the map.

### Bug fixes

**Shift+M and Shift+C did nothing at all** (`input_stack::pressed`).
`key_pressed()` clears the flag inside the call whatever the caller then does
with the answer, so reading the key and *then* declining because a modifier was
held destroyed the press on the way past -- and plain C (the time) and plain M
(the things list) both run before `buffer_keys`. Muting a buffer and copying a
line have never worked. The modifier test now happens before the key is read,
so a handler only ever consumes a press it is going to act on. It is the same
trap that once left B silent, and nothing about it is visible at either call
site.

**A player who walked out of earshot was never forgotten** (`ACT_PEERS` in
`session.nvgt`). An empty peer list returned early, skipping the pruning loop
below it, so their beacon went on sounding at the spot they were last heard at
for the rest of the session. `session::reset()` also never cleared `known`, so
a face from one session followed you into the next.

**A queued step survived being moved** (`cancel_pending_step`, called from
`teleport`, `black_out`, `survival_blackout` and `throw_rider`). An intent that
arrives early is held until its tick comes round, which is what makes a held
key walk evenly -- but it is a request to step from where the player was
standing when they made it, so the first thing you did after blacking out and
waking at home was take a step you had asked for on the other side of the map.

**Boiling water destroyed it.** `water` cooks into `boiled_water`, nothing
consumed `boiled_water`, and the pot's `use` block named only `water` -- so
boiling a pot turned ten mouthfuls into ten mouthfuls of something nothing in
the game could drink, and the only thing boiling did was lose you your water. A
vessel now gives back whatever is actually in it: the named kind is a
preference, and anything else it `holds` will do.

**The pot restored no thirst.** Its `use` block had no `thirst_restore`, so it
defaulted to none -- and the pot is the only water vessel a player can actually
obtain, by way of clay. The mug was a throwable with a description and nothing
else; it holds and pours now, like the small vessel it is.

**The bike could land on top of you** (`throw_rider`). A crash dropped the bike
where the rider still stood and then tried to move them clear; with a bicycle
solid, a failed move -- a wall behind, which is what a crash tends to mean --
left them standing inside a metre of bicycle with nowhere to walk. The body
moves first and the bike lands where the body was, which cannot produce that
whichever way the move goes.

**A built statement left a blank line behind it** (`remember_statement`). It
wrote a newline before every line whatever the file already ended with. The
ending is read first now, so the break goes in only when the last line is
unterminated -- which is the case that would otherwise join a built line onto
the end of an existing one.

**`find_log_dir` tested nothing.** It compared an unsigned count against zero,
which is true whatever is there.

**The beacon timer survived a sign-out** (`me.reset_beacon()` in `run_game`),
holding off the first sweep of the next session.

### Changed

**Signing in to a server running from source makes you staff** (`dev_admin` on
`connected_player`, granted in `admit`; `is_staff()` replaces the direct
`p.account.is_admin` checks). Rank used to be stamped into the account file at
*registration* on a dev build, which missed every account that already existed
-- including the author's, which is why ctrl+B refused them on their own
machine.

Both doors grant it, because both end in `admit()` -- registering on a
developer's build makes an account staff from its first moment, and signing in
to one makes any account staff for that visit. One rule in one place rather
than two copies to fall out of step.

The grant is now per session and is **not written to the account**, which is
strictly better than the old rule as well as broader: a developer's account
file carries no rank that somebody else's compiled public server would honour.
`server/admins.txt` stays the persistent, deliberate route, and the one that
makes a fresh server recoverable. `dev_accounts_are_admin` still switches the
whole thing off for a test or a source-run public server.

**Enter is the main interaction key** (`open_person_menu`, `do_menu_pick`,
`do_give`, `do_barter` in `gs_people.nvgt`). It no longer picks one of the
things you might want from a person -- it asks them, and the server answers
with a menu built from that person's own JSON: talk, ask about work if they
have any, trade if they trade at all, give them something, offer something in
exchange. Somebody with no `job` has no work in their menu, so the list is
never a set of options that turn out not to apply.

The person's id rides in the menu name (`person:tomas`), because people walk:
the nearest person when a menu opens is not necessarily the nearest one when it
closes, and a choice must land on who it was about.

Giving and bartering need one item chosen out of the bag, and the bag is
already a screen -- `bag_screen::choose_one` opens it as a chooser and hands
the name back. **What somebody will swap is read from what they already `buys`
and `sells`**, not from a barter table: offer something they buy and they hand
back the most valuable thing they stock that the price covers; offer something
they do not buy and they say so. The character file decides, not the code.
`says.gift` is what they say when handed something.

**Everything positioned is muffled now, not just footsteps and heard events.**
Player and NPC beacons already were; fires and door sounds are now too, which
meant both had to go out **per listener** rather than as one broadcast -- how
buried something is is a fact about the pair. `fire_registry::serialise_for`
adds a blockage column per listener, and a fire's loop is restarted when the
muffling has moved enough to hear (the filter is fixed when a loop starts), with
a threshold so a step sideways does not restart it.

**A wall between you and a sound muffles it** (`world::blockage_between`,
`world_audio::muffle`). Not just quieter -- duller, which is the cue that
places something on the other side of a wall rather than far away. The physics
is the mass law: transmission loss rises about 6 dB per doubling of frequency
and per doubling of surface mass, so a wall takes the top off before it takes
the level off ([mass law](https://www.sciencedirect.com/topics/engineering/mass-law),
and the STC figures the material weights are ordered by --
[brick](https://www.gobrick.com/media/file/5a-sound-insulation---clay-masonry-walls.pdf) ~45,
[drywall on studs](https://commercial-acoustics.com/guides/sound-transmission-loss-stl-rating-101/) ~33).

The server marches the line from listener to source in quarter metres, adds up
each wall's material weight, and sends one number from 0 to 1 -- with each peer
in the snapshot and on every `ACT_HEARD`. Per listener, because how buried
something is is a fact about the *pair*: `heard_at` now sends one packet each
rather than broadcasting one. The client turns it into a cutoff falling from
22 kHz toward 300 Hz plus up to 9 dB off, attached to the **individual sound**
(`pool.items[slot].handle.effects_chain`) rather than to a mixer, because two
things at once can be buried differently.

**An open door is a hole for sound, and needed no code to be one.** Opening a
door unframes its area, so the march walks down the doorway and finds nothing.
That falls out of the door mechanism that was already there.

The physics engine is deliberately not used. `reactphysics.cpp` is available,
but occlusion through it would mean mirroring every wall into a second
collision world -- a second definition of what is solid, which is the one thing
this project refuses to have. The coordinate map is already that truth, and
marching it is the same computation.

**Talking has no key of its own; enter does it** (`talk_to_nearest` in
`gs_people.nvgt`, `do_use` in `gs_hands.nvgt`). `V` is gone. Enter already
means "the thing in front of me", and a person is the most obvious thing there
is; it comes after picking something up and before reading a sign, because
somebody standing with you is more urgent than words painted on the ground.

**People are in the K menu** (`offer_places`). K already means "the things
around here that are not loose objects", and a third key for a third list is a
key nobody remembers. They are followed like an item rather than like a place,
though -- a wall stays where the list said it was and a person walks off -- so
every trackable entry now carries **its own kind** (`id,kind,x,y,z,name`), and
`track_person` looks them up by id on every ping.

**The people are one JSON file each in `server/npcs`, and `data/` is gone**
(`npcs.nvgt`, `server/npcs/*.json`). They lived in one `data/npcs.txt` in a
verb-first syntax of their own: a second parser to maintain, a second syntax to
remember, and one file two authors could not add two people to without
colliding. The items settled that question already. `id` defaults to the
filename, so renaming a person is renaming their file, and a person who will
not parse is one broken person reported by name while the rest of the town
still turns up.


**The spire sweeps a line instead of stepping a cursor** (`do_look` in
`gs_senses.nvgt`, `spire_controls` in `game_loop.nvgt`). Shift and an arrow now
looks that way: one press walks outward to `SPIRE_RANGE`, collects what it
passes with how far out each was, stops at the first thing that cannot be seen
through, and speaks the lot. There is no cursor, nothing to close, and nothing
to put back at your feet -- `spire_open`, `spire_x/y/z`, `spire_from_x/y` and
`close_spire` are all gone, and Escape is free again.

This file and `gs_senses.nvgt` both used to assert that a stepped cursor "is
how SimpleFighter's spier works". It is not, and `spier.nvgt` settles it:
`spy(direction, distance)` walks the line collecting `"<what>: <n> feet"` and
breaks at the first blocker. One press, one look. That is also the right model
on its own terms -- you do not move your eyes a metre at a time asking what is
at each point.

The sweep steps in **quarter** metres, not whole ones: the starting map's west
wall is 0.4 m thick and a one-metre stride walked straight over it and reported
what was behind. A look that misses a wall is worse than no look -- it is a
wrong answer given confidently. Distances are still spoken in whole metres.
Answered in one packet (`ACT_SPIRE` / `ACT_LOOKED`) because twenty round trips
to walk a line would be twenty chances to be out of date.

**The builder's menu is sent by the server** (`BUILDABLE_MENU` and
`do_menu_ask` in `gs_builder.nvgt`, `builder_ui.nvgt`). Which statements a map
can contain is the map format's business and the server owns the parser; the
client held its own hardcoded list of build types alongside the server's
`BUILDABLE` check, which is two definitions of one fact, and the day the parser
learns a new statement only one of them changes.

Now there is one list. Each entry carries what the client must ask for -- the
shape of the area (`solid`, `flat`, or a `point` where you stand), which sound
palette to audition, which prompts to type and whether they are required -- and
`build_one` drives it generically. `build_tile`, `build_zone`, `build_wall`,
`build_door`, `build_ambience`, `build_music_zone`, `build_sign`, `build_heat`
and `place_item` are all replaced by that one function. The client still owns
the palettes, because only the client knows which surfaces the game can
actually play.

`ACT_MENU_ASK` / `ACT_MENU` are generic, from Vengeance of the Mocking Jay's
`server_menu`: ask for a menu by name, get an intro and `label|id` lines back.
A future server-driven menu costs no new packet. A player without rank gets
**silence** rather than a refusal -- naming the menu would confirm the builder
exists and list what it can write.

**The server does two things on a clock now**, both from the reference
server's run loop (`aidocs/event-loop.md` in that repo):

- `drop_silent_peers()` disconnects a peer 30 s after it connects if it never
  signed in. Without it, opening a socket and saying nothing holds one of the
  host's connection slots for ever, at a cost of one packet.
- `persist_all()` runs every 60 s, not only on sign-out and shutdown. A crash
  or a pulled plug used to lose everything since sign-in. Each player's save is
  wrapped separately: one account with a bad file used to abort the sweep and
  silently unsave everyone after it in the list.

**Account files are written to one side and renamed into place**
(`accounts.nvgt`). `f.open(path, "wb")` truncates before a byte is written, so
a process that dies mid-save left a zero-length or half-written account -- a
character gone. That was survivable when a save only happened on sign-out;
with a save every sixty seconds it is sixty times the exposure per hour, so
the autosave above made this a prerequisite rather than a nicety. The record
goes to `<name>.plinfo.tmp`, the old file is deleted, and the temp is renamed
over it; `load` finishes an interrupted rename before reading, so at every
instant one of the two names holds a whole account. `file_move` refuses an
existing destination on Windows, which is why the delete is not optional. Same
answer as the reference server's `atomic_write`, arrived at for the same
reason.

**The bike has one movement loop, not a tire loop per surface**
(`bike_audio.nvgt`). `tires_concrete` is now `bikemove`: the sound of the
wheels turning, like an engine, running whenever the bike is in motion and
silent when it is not. The other eight `tires_*` files are deleted, and
`changetile` carries what the ground is -- once, as you cross onto it, which is
when you want to know. The quiet end of the loop went from -30 dB to -16 dB,
because at -30 it was inaudible: freewheeling to a halt left only the coast
loop and the bike stopped sounding like a bike. Coast now plays *over* the
movement rather than instead of it. `vehicles/bike/get` is deleted too --
picking a bike up is `items/get/bike`, the same as picking anything else up --
and `import_sounds.py` no longer maps either set.

**`R` sits down and stands up; the scan on `R` is gone** (`gs_hands.nvgt`,
`game_loop.nvgt`, `session_intents.nvgt`, `net_protocol.nvgt`). `S` is unbound.
`ACT_SCAN` / `ACT_SCANNED`, `do_scan`, `SCAN_RANGE`, `report_scan` and
`session.scanned` are all removed; `world::scan` stays, because the trackables
menus are built on it. The affordance aidocks/03 section 6 asked for is not
lost -- the spire and the camera answer "what is at this point", one point at a
time, which is the better shape for it; specs updated to say so rather than
still describing the list.

**The radar sound is the bike's now, which is what it was always for**
(`world::clear_ahead`, `clear` on the riding state, `bike_audio::radar`).
`ui/radar_wall` used to tick once per thing a scan found. It is a proximity
warning: while a rider is moving, a tone repeats -- slower, quieter and lower
the further off the obstacle -- and stops the moment nothing is ahead, so
steering away from a wall is audible.

`world::clear_ahead` probes along the heading in `RADAR_STEP` increments out to
`RADAR_RANGE`, returning metres or -1. Short steps rather than one wide
`get_area`, for two reasons: the proximity distance has to stay at or below 1.0
(map.cpp:197 takes a much looser path above it), and a step under the thinnest
wall anyone would build cannot tunnel through one. The edge of the world counts
as a wall, as it does in `try_move`. Both constants live in `shared/vehicle.nvgt`
-- the server probes to `RADAR_RANGE` and the client scales the tone against it,
so a disagreement would quicken the tone at the wrong distance.

Answered server-side because the client holds no copy of the map's walls, and
carried on the riding half of the state packet, which already goes out at 20 Hz
while riding. Not sent on foot. `tests/smoke_world.nvgt` covers the probe
(including that it does not tunnel through the 0.8 m wardrobe);
`tests/smoke_ride.nvgt` covers the field arriving and going quiet on dismount.

### New features

**Dirty and wet** (`gs_survival.nvgt`, `gs_water.nvgt`, `gs_hands.nvgt`,
`towel.json`, `starting.map`). Two new survival stats, 0-100 percent:
dirty and wet. Pressing W reports both. Dirty increases at 1 per minute;
wetness fades at 2 per minute unless in water. The bedroom is bigger and
has a bathroom attached.

**Towel** (`towel.json`, `gs_hands.nvgt`, `gs_water.nvgt`). Hangs on the
bathroom wall at head height. Jump and press enter to grab it. Fits in
your bag. Space with it in hand dries you by 15% per use.

**Shower** (`gs_hands.nvgt`, `gs_survival.nvgt`, `starting.map`). Stand in
the shower with empty hands and press enter. 1 minute, plays
`shower/shower.ogg`. Dirtiness drops to 0, wetness jumps to 100.

**Extended reach while airborne** (`gs_hands.nvgt`). Jumping doubles
pickup reach (1.5 m on ground, 3 m airborne) so items on walls can be
grabbed mid-jump.

**NPC tracking** (`Y` key, `gs_tracking.nvgt`, `gs_movement.nvgt`, `npcs.nvgt`).
`Y` opens a list of the people near you, nearest first, each with how far
away they are. Choose one and a beacon starts at them, the same as M for
things and K for places. N says where they have got to, and shift-N stops.
NPCs walk, so their position is looked up again on every ping rather than
taken from the list.

You cannot walk through people. Walking into an NPC bumps into them with the
`walls/person` sound, the same as walking into a wall. The check uses the
same radius as a player body (0.3 m), and the bump comes from the NPC's
position so it is heard where they are.

The spire and camera already found NPCs at a point; this makes them solid
to walk into and gives them their own tracking key.

**K is places only** (`gs_tracking.nvgt`). People were removed from the K
(places) list; they are now only in the Y (npcs) list.

**Bike eject lands you behind the bike** (`gs_riding.nvgt`). When thrown off,
you land a few steps backwards and diagonally to one side, so you can hear
your own hard landing sound.

**NPCs wander when idle** (`npcs.nvgt`). When an NPC reaches its scheduled
stop, it now drifts slowly within 3 metres -- picking a random nearby point,
walking there at half speed, then waiting a few seconds before picking another.
Mara and the others move gently back and forth rather than standing frozen.

**Admin commands /give and /bone** (`gs_people.nvgt`, `items.nvgt`).
`/give <item> [player]` creates an item from the registry and adds it to a
player's bag (self or named). `/bone [player]` heals all broken bones
instantly. Both are staff-only and logged.

**Hunger and thirst** (`server/includes/gs_survival.nvgt`, `shared/net_protocol.nvgt`,
`server/includes/itemfiles.nvgt`). Thirst and hunger each grow over time and
start at zero. At 1000 the player blacks out and wakes at home -- same as
health reaching zero. Pressing S says thirst, pressing U says hunger, each
with a plain number and a warning at 500, 750 and 900.

Drinking from a natural water source (pond, spring, puddle) reduces thirst by
30. Drinking from a bottle reduces it by 80. Drinking from a juice box
reduces it by 60. Eating raw food (egg, tuna_can) reduces hunger by 25;
fried egg by 50; bread by 40. The amounts are on the item detail
(`thirst_restore`, `hunger_restore` in the JSON `use` block), so adding a
new food or drink is a file.

Thirst drains at 5 per minute (blackout in about 3 hours 20 minutes), hunger
at 4 per minute (about 4 hours 10 minutes). The asymmetry means the two
warnings come at different times rather than stacking.

Persistence: hunger and thirst are saved with the account and restored on
sign-in, so you cannot log out to reset them. `stored_account` gains two
new trailing fields, read lazily so older save files still work.

**Immediate save on every change** (`game_server.nvgt`, `gs_session.nvgt`).
Every action that modifies persistent state (move, pick up, drop, eat, drink,
/heal, /give, /bone, etc.) now marks the player dirty, and `flush_dirty()`
writes all dirty accounts to disk at the end of each tick (~17 ms). The old
60-second autosave interval is removed. This is non-blocking: the action
handler sets a flag and moves on; the actual disk write (atomic write-tmp,
delete, rename) happens once per tick in the background. A server crash or
power cut loses at most one tick of progress instead of up to 60 seconds.

**Music** (`client/includes/music.nvgt`, `music` and `music_zone` in
`server/includes/mapfile.nvgt`). The controller is Vengeance of the Mocking
Jay's, whose two good ideas are a "same track, still playing" short circuit
and boxes that swap the track as you walk through them, remembering where each
one had got to. A map names one track for itself and any number of
`music_zone` boxes with their own; both travel to the client in `ACT_WORLD`
beside the ambiences, and `music_player.track_for()` answers which belongs
where. Deliberately **not** through `sound_pool`: music has no place in the
world, so it is one plain `sound` on the music mixer, unpositioned, unaffected
by heading. `track_for` is separate from `update` so the decision is testable
with no sound device, and so two adjacent zones naming the same track do not
restart it at the seam. A track that will not load is remembered as missing
rather than retried every iteration. `music/menu` plays under the main menu if
a file of that name exists; nothing is shipped, so the default is silence.
`ow_menu`'s page up and page down now move the music **mixer** rather than the
one sound that happened to be playing, which was overwriting a zone's own
level. The builder gets a music zone item, and previews tracks through the
music channel rather than the pool -- arrowing down a list of songs through
`play_here` would have stacked whole tracks on top of each other.

**Fire** (`server/includes/fires.nvgt`, `gs_fire.nvgt`,
`client/includes/fire_audio.nvgt`). Survive the Wild's fire system, with two
things changed. Fuel is counted in **ticks**, not seconds -- the table in
`world.nvgt` is written in seconds because that is how a person thinks about a
campfire, and multiplied up once at ignition. And a lit fire is a **real heat
source**: its area goes into the coordinate map with `AREA_HEAT`, so
`gs_cooking`'s `w.heat_at` finds it exactly as it finds the stove, and the two
systems are joined by no line of code at all. Going out calls `unframe()` on
that area, which is the doors' mechanism.

What lights a fire is a property of the thing, not a list in the fire code:
`"lights": {}` lights one alone, `"needs": "matchbox"` wants the box in the
other hand, `"strikes_on": [...]` names ground rough enough to strike on, and
`"burns": {"for": 180}` is what makes something firewood (`itemfiles.nvgt`).
Space with a lighter strikes; space with firewood at a fire feeds it, ahead of
`use_held` for the same reason filling a pot comes before drinking from it; T
with a match and its box is the same striking reached the other way round.
What the ground is worth is a table beside the gatherables, keyed by surface,
so leaf litter burns wherever it is and nobody marks a clearing. Water refuses;
unlisted ground still takes a light briefly, because refusing everything
unnamed would make most of a map unlightable for no reason you could hear.

The client is never sent "a fire was lit". The server broadcasts every fire
alight whenever the list changes (`ACT_FIRES`), and `fire_audio` makes every
sound out of the difference: appeared is struck and burns, turned low settles,
gone goes out. An event you were out of range for is one you never get; a list
is simply true, so a fire lit an hour ago sounds right to somebody who has
only just walked up to it.

`world_packet()` on `game_server` now builds the `ACT_WORLD` message in one
place, because it is sent from two -- on join, and again to everybody when the
builder adds a door, an ambience or a music zone. Built twice, the two would
have drifted the first time a field was added; they already had.

`fire.ogg` from the sound mine becomes `fire/loop` (the steady burning), which
is a different thing from the `fire/burn` set already there (what putting fuel
on one sounds like); `tools/import_sounds.py` records the mapping.
`tests/smoke_fire.nvgt` and `tests/smoke_music.nvgt`.

### Bug fixes

**`B` had been silent since the builder moved onto ctrl+B** (`game_loop.nvgt`).
`key_pressed()` is **consuming** -- NVGT clears the flag inside the call
(`src/input.cpp:179`) -- so the second question about one key in one iteration
always answers no. B had two handlers, the ctrl+B check ran first, ate the
press, and left B permanently dead. Nothing about that is visible in the code:
both lines look like ordinary independent tests. The press is read once into a
local now and the modifiers decide which handler it was. Recorded in CLAUDE.md;
it is the same class of trap as the `&in` one.

**Ctrl+B did nothing, and said nothing about why.** It was refused correctly --
the account asking had no rank -- but the previous commit made a non-admin's
request answer with *silence*, on the reasoning that naming the builder tells
somebody it exists. That is indistinguishable from a key that is not bound,
which is exactly how it looked to the developer whose own account had no rank
yet, and it hid nothing anyway: `do_build` has always refused a non-admin out
loud. It now answers with the same words.


**Following something now stops when you get there** (`step_tracking` in
`gs_tracking.nvgt`). The beacon kept sounding at a thing you were standing on,
which is the game failing to notice you arrived. The server checks the
distance on every ping and, within `TRACK_ARRIVED` (1.5 m — the same reach you
pick something up from), clears the tracking and sends `arrived`; the client
stops the loop and says where you got to. Arrival is decided server-side
because it is the half that knows where both of you are.

**And the server now pushes where the tracked thing is, every 700 ms**, rather
than only when `N` is pressed — `TRACK_PING_TICKS`, straight from the
reference server's `playerloop()`. That is the part that makes following work:
a beacon the client only moves on a key press points at where the thing *was*.
A `ping` says nothing; something speaking every 700 ms would be unusable.
`track_position()` is now the single lookup behind the ping, the distance key
and arrival, so they cannot disagree about where something is. A followed thing
that stops existing sends `lost`.

**The bag opened on a timer instead of on the answer** (`bag_ui.nvgt`,
`service_pending_answer` in `game_loop.nvgt`). `open()` asked for the list and
then spun for twenty iterations before opening with whatever had arrived. On
the loopback that is invisible; on anyone else's server it opens a bag that is
empty or one edit stale, and it freezes the client — footsteps, other people,
everything — for as long as it waits.

Vengeance of the Mocking Jay does not do this anywhere: its client sends
`{"action":"inventory"}` and returns, and `netinventory_open` syncs the list
and opens the screen. Ours now matches — a key press only asks and records what
it asked for; `service_pending_answer()`, one call an iteration, opens the
screen when the answer lands. The bag, both trackable menus, who-is-nearby and
trading were all on the blocking pattern and are all converted; `await_reply`
is gone. `ANSWER_PATIENCE_TICKS` (3 s) is not a wait — it is when the client
admits the answer is not coming.

**Opening the bag played its open sound twice and read the whole bag out over
the item it was announcing** (`ACT_CARRYING` in `session.nvgt`). That handler
queued a notice carrying the `ui/invopen` sound, so every inventory answer
sounded and spoke -- and since the server sends one after every pickup, drop
and gather, each of those recited the entire bag on top of its own line.
`ACT_CARRYING` is an answer, not an event: it is stored now, and whoever asked
for it presents it.

**The bag screen browsed a stale list after using a hand** (`do_hand` in
`gs_hands.nvgt`). Taking something out into a hand, or putting it back, changed
`p.carrying` server-side and sent only `ACT_HANDS`, so the open bag still
offered an item that was now in your hand. Both paths call `send_inventory`.

**Everything picked up goes to the bag, including the bike.** The `bulky` flag
sent big things into a free hand instead and refused the pickup when both were
full -- one rule became two, and which applied was invisible until it happened.
`ITEM_BULKY`, `item_kind::bulky` and `catalogue::is_bulky` are gone along with
the flag in `bike.json` and `box.json`; picking something up can no longer be
refused. Getting on the bike is now the same two steps as using anything else.

**Gathering sounds like the thing you took, not like a footstep**
(`do_gather`). It played `tiles/<surface>`, which is the walking sound: taking
dirt was indistinguishable from stepping on it, and said nothing about what you
now had. Now `items/get/<resource>`, which falls back to the generic pick-up.

**The tracked thing is a loop where it is, not a tick per press**
(`place_tracking_beacon` in `game_loop.nvgt`, `world_audio::move_loop`). Each
answer used to come with a one-shot at the thing, which put the whole burden of
navigating on pressing `N` repeatedly -- between presses there was nothing to
walk towards. Choosing something now starts a quiet loop at it that lasts until
you stop following; `N` is words only. Every answer repositions the loop
through `sound_pool::update_sound_3d`, so following something being carried off
keeps up as fast as you ask.

**Following something, and asking who is nearby, always said "No answer from
the world"** (`await_reply` in `game_loop.nvgt`). It took `bool&in ready` and
spun until the flag turned true. An `&in` reference to a primitive is a *copy
taken at the call*, not a live view: NVGT sets `asEP_ALLOW_UNSAFE_REFERENCES`
(`src/nvgt_angelscript.cpp:413`) but that only unlocks plain `&`, so the flag
inside the loop could never change. `M`, `K` and `P` therefore ran out their
sixty iterations however fast the server answered, and reported it as a network
fault -- which is why it read as a connection problem rather than a bug. Now
`bool&`. Verified by experiment rather than inferred, and written into the
engine-facts table in CLAUDE.md beside the `&out` twin.

`tests/smoke_globals.nvgt` gains the shape as an assertion, and the two globals
this release added (`tunes`, `fires`) -- that file exists to hold everything
`main.nvgt` holds at file scope, and it had fallen behind.

### Removed

`tests/smoke_audio_pool.nvgt`, the one-line reproduction of the
`sound_default_mixer` heap corruption, is gone at the author's request now
that the fix has held. The rule it guarded -- never set `sound_default_mixer`,
every play names its mixer -- stays in CLAUDE.md and in `mixers.nvgt`.

**The standalone server has a window on Windows, and Escape stops it**
(`server/server.nvgt`). `show_window` is attempted only when `PLATFORM` names
Windows, and only its success turns the key on — the window is what makes the
key readable at all, since `key_pressed()` reports only presses that arrived at
our own window. A headless host has nothing to attach a window to, so the
attempt fails there and the loop runs exactly as before with Ctrl+C.

`shutdown()` now calls `persist_all()` first (`gs_session.nvgt`). An account is
written only when its player signs out, so stopping a server with people still
connected discarded everything they had done since signing in — which Escape
makes a one-key mistake. The field copying `on_disconnect` did inline is now
`persist()`, shared by both paths so neither can quietly save less than the
other. The tests already `leave()` before `shutdown()`, so `persist_all()` finds
nobody playing and changes nothing there.

**Space uses the selected hand, and the item decides what that means**
(`server/includes/gs_water.nvgt`, `use` in the item files). `{"does":"drink"}`,
`"eat"`, `"ride"`, `"swing"` -- a bottle is drunk from, a tin eaten, a bike got
on, a knife swung. Adding a thing that does something new is a file, not a
branch in the game loop. With the hand empty it is about where you stand:
water underfoot is drunk from, dry ground that yields is dug.

**Water.** A table of drinkable surfaces in `world.nvgt` beside the
gatherables (`water`, `shallow`, `spring`, `puddle`; deliberately not marsh or
swamp). Standing in it, space fills what you hold and drinks when your hands
are empty. A pot takes plain `water` and holds ten; a bottle takes
`stored_water` and holds fifty. `boil_held` in `gs_cooking` boils a held
vessel's resource over heat, which is cooking's machinery applied to a counted
resource rather than to a thing inside a container. `pot` (2 clay), `water`,
`boiled_water` and `knife` added; `tests/smoke_water.nvgt`.

### Changes

**The builder moved from `F7` to `Ctrl+B`.** Plain `B` still speaks the place
you are in; plain presses reject modifiers, so the two do not collide.

**A staff command from a non-admin now answers nothing at all** -- no refusal,
no sound, and the line is swallowed rather than broadcast. "You cannot do that"
confirmed both that the command exists and that rank was the only thing
missing. Still logged server-side, since a run of attempts is worth seeing.

**`design/` and `design prompts/` are one folder, `aidocks/`**, with the
prompts at `aidocks/prompts/`. They read as spec-plus-appendix when they were
the thing every spec answers to. Naming follows the author's other project.

**Added `.gitattributes`.** The repo is CRLF and now says so, so git converts
at commit time. This removes the reason for the post-edit normalisation pass
that had been turning one-line changes into whole-file diffs.

**The client no longer decides what space does.** It sends the press and which
hand is selected -- a cursor it legitimately owns -- and `do_space` does the
rest. It used to branch on its own copy of what was held to choose between
gathering and mounting.

**`drinks` became `use`,** and drinking moved off `T`. `T` is only ever about
combining two hands now; using one thing on its own is space.

**`holds` takes several kinds,** so a pot can hold water and boiled water at
the same ten.

### Bug fixes

**`B` had been silent since the builder moved onto ctrl+B** (`game_loop.nvgt`).
`key_pressed()` is **consuming** -- NVGT clears the flag inside the call
(`src/input.cpp:179`) -- so the second question about one key in one iteration
always answers no. B had two handlers, the ctrl+B check ran first, ate the
press, and left B permanently dead. Nothing about that is visible in the code:
both lines look like ordinary independent tests. The press is read once into a
local now and the modifiers decide which handler it was. Recorded in CLAUDE.md;
it is the same class of trap as the `&in` one.

**Ctrl+B did nothing, and said nothing about why.** It was refused correctly --
the account asking had no rank -- but the previous commit made a non-admin's
request answer with *silence*, on the reasoning that naming the builder tells
somebody it exists. That is indistinguishable from a key that is not bound,
which is exactly how it looked to the developer whose own account had no rank
yet, and it hid nothing anyway: `do_build` has always refused a non-admin out
loud. It now answers with the same words.


**Following something now stops when you get there** (`step_tracking` in
`gs_tracking.nvgt`). The beacon kept sounding at a thing you were standing on,
which is the game failing to notice you arrived. The server checks the
distance on every ping and, within `TRACK_ARRIVED` (1.5 m — the same reach you
pick something up from), clears the tracking and sends `arrived`; the client
stops the loop and says where you got to. Arrival is decided server-side
because it is the half that knows where both of you are.

**And the server now pushes where the tracked thing is, every 700 ms**, rather
than only when `N` is pressed — `TRACK_PING_TICKS`, straight from the
reference server's `playerloop()`. That is the part that makes following work:
a beacon the client only moves on a key press points at where the thing *was*.
A `ping` says nothing; something speaking every 700 ms would be unusable.
`track_position()` is now the single lookup behind the ping, the distance key
and arrival, so they cannot disagree about where something is. A followed thing
that stops existing sends `lost`.

**The bag opened on a timer instead of on the answer** (`bag_ui.nvgt`,
`service_pending_answer` in `game_loop.nvgt`). `open()` asked for the list and
then spun for twenty iterations before opening with whatever had arrived. On
the loopback that is invisible; on anyone else's server it opens a bag that is
empty or one edit stale, and it freezes the client — footsteps, other people,
everything — for as long as it waits.

Vengeance of the Mocking Jay does not do this anywhere: its client sends
`{"action":"inventory"}` and returns, and `netinventory_open` syncs the list
and opens the screen. Ours now matches — a key press only asks and records what
it asked for; `service_pending_answer()`, one call an iteration, opens the
screen when the answer lands. The bag, both trackable menus, who-is-nearby and
trading were all on the blocking pattern and are all converted; `await_reply`
is gone. `ANSWER_PATIENCE_TICKS` (3 s) is not a wait — it is when the client
admits the answer is not coming.

**Opening the bag played its open sound twice and read the whole bag out over
the item it was announcing** (`ACT_CARRYING` in `session.nvgt`). That handler
queued a notice carrying the `ui/invopen` sound, so every inventory answer
sounded and spoke -- and since the server sends one after every pickup, drop
and gather, each of those recited the entire bag on top of its own line.
`ACT_CARRYING` is an answer, not an event: it is stored now, and whoever asked
for it presents it.

**The bag screen browsed a stale list after using a hand** (`do_hand` in
`gs_hands.nvgt`). Taking something out into a hand, or putting it back, changed
`p.carrying` server-side and sent only `ACT_HANDS`, so the open bag still
offered an item that was now in your hand. Both paths call `send_inventory`.

**Everything picked up goes to the bag, including the bike.** The `bulky` flag
sent big things into a free hand instead and refused the pickup when both were
full -- one rule became two, and which applied was invisible until it happened.
`ITEM_BULKY`, `item_kind::bulky` and `catalogue::is_bulky` are gone along with
the flag in `bike.json` and `box.json`; picking something up can no longer be
refused. Getting on the bike is now the same two steps as using anything else.

**Gathering sounds like the thing you took, not like a footstep**
(`do_gather`). It played `tiles/<surface>`, which is the walking sound: taking
dirt was indistinguishable from stepping on it, and said nothing about what you
now had. Now `items/get/<resource>`, which falls back to the generic pick-up.

**The tracked thing is a loop where it is, not a tick per press**
(`place_tracking_beacon` in `game_loop.nvgt`, `world_audio::move_loop`). Each
answer used to come with a one-shot at the thing, which put the whole burden of
navigating on pressing `N` repeatedly -- between presses there was nothing to
walk towards. Choosing something now starts a quiet loop at it that lasts until
you stop following; `N` is words only. Every answer repositions the loop
through `sound_pool::update_sound_3d`, so following something being carried off
keeps up as fast as you ask.

**A pot filled with boiled water.** `fills_with` returned the first kind in
`holds`, and the order `get_keys()` returns is the JSON library's -- it came
back alphabetically. A vessel now fills with what you drink from it.

**The bag spoke ids, not names.** `inventory.describe()` read its own keys, so
it said "20 boiled_water", underscore and all, to a player who only ever hears
it. It takes the catalogue now.

### Earlier this release

**Water, and things that open** (`opens_into`, `holds`, `drinks` in the item
files; `gs_crafting`). A sealed water bottle opened with `T` becomes an opened
bottle, fifty `stored_water`, and a `cap`. The water is a counted resource in
the bag rather than an object, because a mouthful is not a thing you can hold.
Each opened bottle `holds` fifty, and the bag refuses more of a held resource
than the things being carried can hold -- so one bottle is fifty, two is a
hundred, and the ceiling falls out of the objects rather than being a number
kept on the player. `T` with an opened bottle and a free hand drinks one.

**Beacon pitches** (`BEACON_PITCH_MIDDLE`/`SPREAD` in `net_protocol`). Every
player gets a beacon pitch between 95 and 105, rolled fresh at sign-in, and it
travels with the peer snapshot so everyone hears the same person the same way.
NPCs get one at load and keep it, since somebody walking the same route every
day should sound like the same person. The nearby list's ticks use it too, so a
tick and a beacon are recognisably one person. Not stored on the account: it is
a way of telling people apart this evening, not a fact about who they are.

### Changes

**Items are JSON only.** `data/items.txt` and `load_items()` are gone; every
kind it held is now a file in `server/items/`, including the ones the map lays
out and the bike. `flags` carries the affordances that file used to own, and
`cooks` moved onto the raw item, since how a thing cooks is a property of the
thing. This closes the two-sources-for-one-thing state the previous release
flagged.

**A thing has one name, and it is its id**, spoken with underscores as spaces.
The `display` field is gone -- a second, prettier name is a second place for
two names to disagree.

**Item descriptions are about the object, not the game.** Several named keys
("press space to get on it") or explained mechanics; they now say what you
would notice about the thing. Keys change; a bottle does not know what a key is.

**A water bottle is not a general container.** It holds water by its own rule,
so it no longer carries `containing` -- otherwise you could put a stone in one.

### Earlier this release

**Items and recipes as JSON** (`server/items/*.json`, `server/recipes/*.json`,
`server/includes/itemfiles.nvgt`). One file per thing: name, description,
class, weight, and what a container holds. `class: container` is the only class
the simulation branches on; the rest is description. Recipes are
`{"recipe": "clay", "requires": {"mud": 1, "dirt": 1}}`, matched as a bag of
names so either hand order works, and required to name exactly two things
because there are exactly two hands. Ships mud, clay, and a lunchbox with three
things in it to exercise `contains`. `tests/smoke_crafting.nvgt`.

**Crafting on `T`** (`server/includes/gs_crafting.nvgt`). `T` is the
interaction key: two things a recipe knows become the thing it makes, a
container takes what is in the other hand, a container with a free hand says
what is inside, and two things with no recipe are named rather than ignored.
The client sends the press and nothing else -- the server reads its own hands.

**`P` says who is nearby**, with which way and how far each one is, and a tick
at each of them. NPCs are included: somebody asking who is nearby means anybody
they could walk up to. `F1` still answers the different question of how many
are on the server.

### Changes

**Picking something up puts it in the bag, not a hand.** Hands are for the
thing you are using. A `bulky` thing is the exception -- a bicycle does not go
in a rucksack -- so those still go to a free hand, and that is now the only way
a pickup can be refused.

**Following is chosen from a menu.** `M` and `K` ask the server for a list and
put it in a flat menu labelled with distances, with a "Stop following" entry;
`N` says where the chosen one is, `Shift+N` stops. It used to step through them
with each press, which meant hearing every name between you and the one you
wanted with no way back. `ACT_TRACKABLES` carries the list; `ACT_TRACK` gained
`items`/`places`/`start`/`stop` modes.

**Gathering reads a table in `world.nvgt`, not the map.** What a surface yields
is a property of the material, so the `gather` map statement is gone: it was a
line every author had to remember, and one missing left a district barren.
Dirt, mud, sand and gravel yield; clay deliberately does not, because clay
ground yielding clay would make the recipe pointless. `starting.map` gains a
mud patch so the recipe has both halves.

**Throwing moved to `Alt+Space`**, on the active hand, since `T` is the
interaction key now. `Alt+Space` was free: `Space` gathers or mounts,
`Ctrl+Space` jumps, `Alt+Shift+Space` drags.

**`P` and `O` are no longer container keys.** `ACT_PUTIN` and `do_put_in` are
removed; putting something into a container is what `T` does when one hand
holds one.

### Earlier this release

**Entity tracking** (`server/includes/gs_tracking.nvgt`). `M` steps through the
loose things near you, `K` through the places, `N` says which way and how far
the one you are on is. Two lists, because "where did I put the mug" and "which
way is the bedroom" are different questions. The server holds the target and
answers with its position *now* -- a client holding a remembered position would
point confidently at where a thing used to be -- and a target that stops
existing stops being followed. The bearing and distance are client-side through
`rotation.nvgt`'s `calculate_x_y_angle` and `calculate_x_y_string3d`, because
they are relative to which way this player faces. `tests/smoke_tracking.nvgt`.

**The map builder** (`server/includes/gs_builder.nvgt`,
`client/includes/builder_ui.nvgt`, `F7`). A developer tool. Mark two corners by
standing at them, pick what to build and what it is made of, and the server
applies the statement to the live world and appends it to the map file. Staff
only, checked server-side. The statement goes through `map_loader`'s ordinary
parser via a new `add_statement()`, so a built wall and a wall in the file are
the same line taking the same path; only a fixed `BUILDABLE` list is reachable.
Doors and ambiences re-broadcast `ACT_WORLD` to everyone already connected, and
a built `item` is dropped immediately, since both are otherwise only resolved
at load. `tests/smoke_builder.nvgt` builds into the real map and restores it.

**A palette you choose by ear.** `ow_menu::preview_with()` takes a focus
callback, so a flat menu plays each option as you land on it. The builder's
surface, material, door and ambience lists are built from `sound_library`'s
enumeration, so a surface added as a folder of sounds appears in the builder
with no code change. The idea is from Vengeance of the Mocking Jay's builder;
the form is ours, because non-negotiable 8 says a list of choices is a menu.

**`monitor_form()` and `ask_text()`** (`client/includes/dialog.nvgt`). One
helper that monitors a form *and* pumps the world, so no form can drop the ENet
peer. Chat, options, account creation, sign-in and the builder's prompts all
went through their own copy of that loop; now there is one, and it pumps
unconditionally rather than only when connected.

### Changes

**`T` opens a container, or throws.** A container in one hand with the other
hand free is somebody about to reach into it, so that is when `T` opens; every
other time it throws. `O` is unbound -- two keys for one decision, and `O` had
no reason to be the opening key. A container cannot be thrown while the other
hand is empty, which is the trade.

**The money key is gone.** `M` is tracking now; `ACT_MONEY`, `ask_money()` and
`do_money()` are removed rather than left unreachable. Notices still carry the
purse, so a purchase still says what is left.

### Bug fixes

**`B` had been silent since the builder moved onto ctrl+B** (`game_loop.nvgt`).
`key_pressed()` is **consuming** -- NVGT clears the flag inside the call
(`src/input.cpp:179`) -- so the second question about one key in one iteration
always answers no. B had two handlers, the ctrl+B check ran first, ate the
press, and left B permanently dead. Nothing about that is visible in the code:
both lines look like ordinary independent tests. The press is read once into a
local now and the modifiers decide which handler it was. Recorded in CLAUDE.md;
it is the same class of trap as the `&in` one.

**Ctrl+B did nothing, and said nothing about why.** It was refused correctly --
the account asking had no rank -- but the previous commit made a non-admin's
request answer with *silence*, on the reasoning that naming the builder tells
somebody it exists. That is indistinguishable from a key that is not bound,
which is exactly how it looked to the developer whose own account had no rank
yet, and it hid nothing anyway: `do_build` has always refused a non-admin out
loud. It now answers with the same words.


**Following something now stops when you get there** (`step_tracking` in
`gs_tracking.nvgt`). The beacon kept sounding at a thing you were standing on,
which is the game failing to notice you arrived. The server checks the
distance on every ping and, within `TRACK_ARRIVED` (1.5 m — the same reach you
pick something up from), clears the tracking and sends `arrived`; the client
stops the loop and says where you got to. Arrival is decided server-side
because it is the half that knows where both of you are.

**And the server now pushes where the tracked thing is, every 700 ms**, rather
than only when `N` is pressed — `TRACK_PING_TICKS`, straight from the
reference server's `playerloop()`. That is the part that makes following work:
a beacon the client only moves on a key press points at where the thing *was*.
A `ping` says nothing; something speaking every 700 ms would be unusable.
`track_position()` is now the single lookup behind the ping, the distance key
and arrival, so they cannot disagree about where something is. A followed thing
that stops existing sends `lost`.

**The bag opened on a timer instead of on the answer** (`bag_ui.nvgt`,
`service_pending_answer` in `game_loop.nvgt`). `open()` asked for the list and
then spun for twenty iterations before opening with whatever had arrived. On
the loopback that is invisible; on anyone else's server it opens a bag that is
empty or one edit stale, and it freezes the client — footsteps, other people,
everything — for as long as it waits.

Vengeance of the Mocking Jay does not do this anywhere: its client sends
`{"action":"inventory"}` and returns, and `netinventory_open` syncs the list
and opens the screen. Ours now matches — a key press only asks and records what
it asked for; `service_pending_answer()`, one call an iteration, opens the
screen when the answer lands. The bag, both trackable menus, who-is-nearby and
trading were all on the blocking pattern and are all converted; `await_reply`
is gone. `ANSWER_PATIENCE_TICKS` (3 s) is not a wait — it is when the client
admits the answer is not coming.

**Opening the bag played its open sound twice and read the whole bag out over
the item it was announcing** (`ACT_CARRYING` in `session.nvgt`). That handler
queued a notice carrying the `ui/invopen` sound, so every inventory answer
sounded and spoke -- and since the server sends one after every pickup, drop
and gather, each of those recited the entire bag on top of its own line.
`ACT_CARRYING` is an answer, not an event: it is stored now, and whoever asked
for it presents it.

**The bag screen browsed a stale list after using a hand** (`do_hand` in
`gs_hands.nvgt`). Taking something out into a hand, or putting it back, changed
`p.carrying` server-side and sent only `ACT_HANDS`, so the open bag still
offered an item that was now in your hand. Both paths call `send_inventory`.

**Everything picked up goes to the bag, including the bike.** The `bulky` flag
sent big things into a free hand instead and refused the pickup when both were
full -- one rule became two, and which applied was invisible until it happened.
`ITEM_BULKY`, `item_kind::bulky` and `catalogue::is_bulky` are gone along with
the flag in `bike.json` and `box.json`; picking something up can no longer be
refused. Getting on the bike is now the same two steps as using anything else.

**Gathering sounds like the thing you took, not like a footstep**
(`do_gather`). It played `tiles/<surface>`, which is the walking sound: taking
dirt was indistinguishable from stepping on it, and said nothing about what you
now had. Now `items/get/<resource>`, which falls back to the generic pick-up.

**The tracked thing is a loop where it is, not a tick per press**
(`place_tracking_beacon` in `game_loop.nvgt`, `world_audio::move_loop`). Each
answer used to come with a one-shot at the thing, which put the whole burden of
navigating on pressing `N` repeatedly -- between presses there was nothing to
walk towards. Choosing something now starts a quiet loop at it that lasts until
you stop following; `N` is words only. Every answer repositions the loop
through `sound_pool::update_sound_3d`, so following something being carried off
keeps up as fast as you ask.

**Delimited lines with optional fields lost them.** `ACT_TRACKED` and
`ACT_BUILT` are packed into delimited strings, and `string::split` drops empty
fields -- so an answer meaning "nothing is being followed" arrived two fields
short and was skipped as malformed. The one case the feature exists to report
was the one case that said nothing at all. Empty fields are now written as `-`
(`dash()` / `undash()` in `session.nvgt`), the same fix the account record
already documents.

### Earlier this release

**Buffers** (`client/includes/buffers.nvgt`, replacing `history.nvgt`). What
the game said, split by kind instead of one flat list: `all`, `chats`,
`private messages`, `deaths`, `server messages`. Comma and period step through
the selected buffer, shift for its ends; square brackets move between buffers;
shift+M mutes one, shift+C copies a line, shift+backslash writes it to `logs/`
and clears it. `all` cannot be muted, and a muted buffer still collects -- what
muting stops is it *speaking* as lines arrive. Which buffer a notice lands in
is decided by the sound the server chose for it, never by matching English
text. Client speech at response level is filed into `all` through a handle
installed on `output` (`output_file_speech_into`), the same pattern
`dialog_init` uses, so `output.nvgt` keeps no compile-time dependency on the
buffers. `tests/smoke_buffers.nvgt`.

**Private messages** (`/pm <name> <message>`, `/r <message>`). Parsed
server-side in `gs_people` like every other command, and delivered as
`ACT_TOLD` rather than `ACT_SAID` so the client can file them in their own
buffer. They ignore earshot and channel -- a private message is not a sound
travelling through a room -- but share chat's rate limit. `last_pm_from` on
`connected_player` is what `/r` answers; it is not persisted, since a reply to
somebody who has left has nowhere to go. `tests/smoke_pm.nvgt`.

**Signs** (`server/includes/signs.nvgt`, `sign` in the map format). An area
with a message: stand in it, press enter, and it is read. Concept lifted from
SimpleFighter. The text is sent when the sign is read and never shipped with
the map, so a client cannot read the world without walking it. Innermost sign
wins when two overlap. Enter now resolves ground item, then sign, then door.

**Items in the map** (`item <kind> <x> <y> [z]`). `data/items.txt` says what a
kind *is*; the map says where one of them is. Placements are applied after the
catalogue loads -- a thing dropped before its kind is known has no display
name. `starting.map` now lays out a mug, a book, a pan, a box, an egg and a
bike outdoors, and two signs.

### Changes

**The spire is a cursor, not a sweep.** Shift plus an arrow steps an inspection
cursor one metre and names what is there and how far out it is; shift plus page
up or down moves it in height. Concept lifted from SimpleFighter's *spier*. The
old `ACT_SPY` ray -- twenty metres, one sentence, on a held key -- is gone: it
listed more than anyone can hold in their head, and being held it re-spoke
several times a second so the speech never finished. `ACT_PEEK` now carries a
`purpose` that comes back with the answer, so the camera and the spire are one
question with two presentations and the server never has to know what a key
sounds like. Walking or escape puts the cursor back at your feet.

**Running is a toggle on `W`**, because shift is the spire's now. The server
side is unchanged; the client just stops deriving `running` from a held shift,
and shift no longer walks.

**Pressing `G` no longer says "camera".** The sound the camera plays at the
first point you move it to says the same thing without a word over it.

### Bug fixes

**`B` had been silent since the builder moved onto ctrl+B** (`game_loop.nvgt`).
`key_pressed()` is **consuming** -- NVGT clears the flag inside the call
(`src/input.cpp:179`) -- so the second question about one key in one iteration
always answers no. B had two handlers, the ctrl+B check ran first, ate the
press, and left B permanently dead. Nothing about that is visible in the code:
both lines look like ordinary independent tests. The press is read once into a
local now and the modifiers decide which handler it was. Recorded in CLAUDE.md;
it is the same class of trap as the `&in` one.

**Ctrl+B did nothing, and said nothing about why.** It was refused correctly --
the account asking had no rank -- but the previous commit made a non-admin's
request answer with *silence*, on the reasoning that naming the builder tells
somebody it exists. That is indistinguishable from a key that is not bound,
which is exactly how it looked to the developer whose own account had no rank
yet, and it hid nothing anyway: `do_build` has always refused a non-admin out
loud. It now answers with the same words.


**Following something now stops when you get there** (`step_tracking` in
`gs_tracking.nvgt`). The beacon kept sounding at a thing you were standing on,
which is the game failing to notice you arrived. The server checks the
distance on every ping and, within `TRACK_ARRIVED` (1.5 m — the same reach you
pick something up from), clears the tracking and sends `arrived`; the client
stops the loop and says where you got to. Arrival is decided server-side
because it is the half that knows where both of you are.

**And the server now pushes where the tracked thing is, every 700 ms**, rather
than only when `N` is pressed — `TRACK_PING_TICKS`, straight from the
reference server's `playerloop()`. That is the part that makes following work:
a beacon the client only moves on a key press points at where the thing *was*.
A `ping` says nothing; something speaking every 700 ms would be unusable.
`track_position()` is now the single lookup behind the ping, the distance key
and arrival, so they cannot disagree about where something is. A followed thing
that stops existing sends `lost`.

**The bag opened on a timer instead of on the answer** (`bag_ui.nvgt`,
`service_pending_answer` in `game_loop.nvgt`). `open()` asked for the list and
then spun for twenty iterations before opening with whatever had arrived. On
the loopback that is invisible; on anyone else's server it opens a bag that is
empty or one edit stale, and it freezes the client — footsteps, other people,
everything — for as long as it waits.

Vengeance of the Mocking Jay does not do this anywhere: its client sends
`{"action":"inventory"}` and returns, and `netinventory_open` syncs the list
and opens the screen. Ours now matches — a key press only asks and records what
it asked for; `service_pending_answer()`, one call an iteration, opens the
screen when the answer lands. The bag, both trackable menus, who-is-nearby and
trading were all on the blocking pattern and are all converted; `await_reply`
is gone. `ANSWER_PATIENCE_TICKS` (3 s) is not a wait — it is when the client
admits the answer is not coming.

**Opening the bag played its open sound twice and read the whole bag out over
the item it was announcing** (`ACT_CARRYING` in `session.nvgt`). That handler
queued a notice carrying the `ui/invopen` sound, so every inventory answer
sounded and spoke -- and since the server sends one after every pickup, drop
and gather, each of those recited the entire bag on top of its own line.
`ACT_CARRYING` is an answer, not an event: it is stored now, and whoever asked
for it presents it.

**The bag screen browsed a stale list after using a hand** (`do_hand` in
`gs_hands.nvgt`). Taking something out into a hand, or putting it back, changed
`p.carrying` server-side and sent only `ACT_HANDS`, so the open bag still
offered an item that was now in your hand. Both paths call `send_inventory`.

**Everything picked up goes to the bag, including the bike.** The `bulky` flag
sent big things into a free hand instead and refused the pickup when both were
full -- one rule became two, and which applied was invisible until it happened.
`ITEM_BULKY`, `item_kind::bulky` and `catalogue::is_bulky` are gone along with
the flag in `bike.json` and `box.json`; picking something up can no longer be
refused. Getting on the bike is now the same two steps as using anything else.

**Gathering sounds like the thing you took, not like a footstep**
(`do_gather`). It played `tiles/<surface>`, which is the walking sound: taking
dirt was indistinguishable from stepping on it, and said nothing about what you
now had. Now `items/get/<resource>`, which falls back to the generic pick-up.

**The tracked thing is a loop where it is, not a tick per press**
(`place_tracking_beacon` in `game_loop.nvgt`, `world_audio::move_loop`). Each
answer used to come with a one-shot at the thing, which put the whole burden of
navigating on pressing `N` repeatedly -- between presses there was nothing to
walk towards. Choosing something now starts a quiet loop at it that lasts until
you stop following; `N` is words only. Every answer repositions the loop
through `sound_pool::update_sound_3d`, so following something being carried off
keeps up as fast as you ask.

**The first thing anybody said was refused.** The chat cooldown subtracted
`last_chat_tick` without treating zero as "never said anything", so any line
sent inside the server's first 45 ticks was answered with "wait a moment".
`may_speak()` / `mark_spoke()` now handle it the way the gather cooldown
already documented.

### Bug fixes (previously recorded)

**The heap-corruption crash** (three native crashes, "system exception",
no record). Deterministic reproduction: `sound_default_mixer` set, a pooled
sound given a *different* mixer. A script-created `sound` adopts the default
mixer without a reference; `set_mixer(other)` releases it; the `sfx` mixer's
count underflows and the engine frees it under the game. `mixers.init()` no
longer sets the default; every sound names its mixer via `route()`. The pool
is back on by default. `tests/smoke_audio_pool.nvgt` guards the trigger.
NVGT's own handler swallows such faults and exits 127, which is why Windows
recorded nothing for most of them.

### Changes

**One rule for a player's sounds** (`body_sound`/`heard_by_others`/`heard_at`
on the server, `audio.play_own` on the client): the maker hears it
unpositioned, everyone in earshot hears it in 3D where it happened. Applied to
steps, jumps, landings, falls, sitting and standing, getting up, bumps, drags,
gathering, picking up, taking out, throwing (at the landing point), dropping,
being hurt, and the bike's crash. As the reference does it.

**A vehicle base class** (`shared/vehicle.nvgt`, replacing
`bike_physics.nvgt`). `vehicle : entity` carries what a vehicle *is*
(wheels, propulsion, terrain, seats, cargo, mass, sound folder) and how it
moves (top speed, drive boost and cooldown, coast, brake, turn and snap
rates, throw speed, down time); the ride physics reads only those numbers.
`bicycle : vehicle` sets the tuned values; `make_vehicle(kind)` is the one
place that knows which item kinds ride. The server holds `connected_player.ride`
as a `vehicle@` and never mentions bikes; the client's audio takes the folder
and top speed from the state. Events are `VEHICLE_EVENT_*`, controls
`vehicle_controls.drive`.

**Body sounds** (`ACT_HEARD`, `heard_by_others`): a jump or a landing is
sent to everyone in earshot with its position; the client plays it in 3D at
them. Your own jump goes through `audio.play_own` -- stationary, since it is
you. **Name check before registering** (`ACT_EXISTS`): the session asks the
server whether the name exists after connecting and only then registers, so
"taken" is a clear refusal. **Forgot my password** button, stubbed.

**Doors are one sound each, unspoken.** `doors/` is exact-named like
`walls/`; a door's map material picks the pair (`door1` → `dooropen1` /
`doorclose1`, via `audio.door_sound`) and bumping it falls back past the
digits to `walls/door`. The door event no longer speaks.

**Hands as the reference says them.** The hands packet carries display
names; 3 says "You have X in your left hand, Y in your right hand, and you
have drawn Z" client-side, with drawn = the active hand.

**Camera repeats while held**, `CAMERA_REPEAT_TICKS`, and its sounds are
pitched (ground 160, walls 200) through a new `pitch` argument on
`audio.play_at`. **No bag in the air; one jump sound per jump** (a local
`in_air` flag cleared on landing, or on its own if the server refused).

**`entity`** (`shared/entity.nvgt`): the base of `connected_player`, `npc` and
`world_item` -- kind, display name, position, and the distance questions
(`within`, `distance_to`, `within_3d`) that four registries each carried a
copy of. Vehicles will inherit it next.

**The camera and the spire** (`gs_senses.nvgt`, `ACT_PEEK`/`ACT_PEEKED`,
`ACT_SPY`). Held G plus arrows moves a point a metre at a time and the server
says what is there -- edge, solid, person, item, heat, air, ground, in that
order -- with a sound played at the point. Shift with an arrow is the spire:
each change along a line, with distance, to the first wall. Answered by the
server because the client has no map.

**Enter is "use what is here"** (`ACT_USE`, `do_use`): the thing in reach into
a free hand, else the door. G is no longer pick-up.

**Walls are one sound each.** `sounds.nvgt` does not group `walls/` by
trailing digits: `broken_glass2` is its own material. And a wall is heard
once per bump, not once per step while the key is held (`bumping` in
`game_loop`).

**The server address is a constant** (`shared/server_address.nvgt`:
`SERVER_HOST`, `SERVER_PORT`). `localhost` means the client hosts the world
in-process and dials the loopback; anything else is connected to. The server
box is gone from both account forms, and `last_host` from the settings.
`server/server.nvgt` listens on the same constant.

**A development build's accounts are admins.** `do_register` grants `admin`
when the *server* is running from source (`!SCRIPT_COMPILED`). It is the
server's own build that decides, so a compiled public server never grants it
whatever a client claims.

**Early steps wait instead of being dropped** (`step_walkers`). The client's
and server's tick boundaries are not aligned, so a held key's intent arrived a
tick early every few steps and was dropped, which was heard as steps, a pause,
steps. The client also asks a few ticks early so a step is always waiting.

**Exceptions are spoken.** NVGT's unhandled-exception message box is unread by
a screen reader; `main()` now catches, writes the call stack to
`client/crash.txt`, says the first line, and returns to the menu.

**Cleanup day.** Dead code out: the pre-networking in-process protocol
(`shared/protocol.nvgt`) and `client_player`'s copies of it, the client-side
`hands_manager` the server had replaced, the bike forwarder, the hard-coded
fallback room (now `tests/fixtures.nvgt`), and a dozen helpers nothing called.
`game_server` is a 455-line core plus seven `gs_*.nvgt` mixins by subsystem;
`main.nvgt` is a 100-line index plus `menu_flow`, `game_loop` and `history`;
`session` is state plus `session_intents` and `remote_player`. Merged: one
`nearest_person()` for five verbs, one `state_of()` for every state packet,
one `send_hands()` for pickup and throw, one `first_existing()` for every
loader, one `join_world()` for the three sign-in flows, one `pump_world()`
for every waiting loop. `ARCHITECTURE.md` at the root maps it.

**All client audio through `sound_pool`** (`client/includes/world_audio.nvgt`).
As asked at the start and not done until now. The pool simulates the listener
with position *and heading*, so turning finally moves the sound field; a bare
`sound_play` never rotated anything. Ambience boxes are ranged loops heard
from the nearest edge outside; the bike's loops are pool slots. The pool's
HRTF flag follows the player's toggle.

**Two truth fixes.** Gathering checked a `hands_empty` flag the *client* sent;
it checks the server's own hands. `C` read a copy of the time set once on
joining, so it was wrong within the hour; C and M ask the server.

**Tests wait on ticks.** `smoke_ride`, `smoke_bones` and `smoke_work` counted
loop iterations where the thing under test is ticks, and passed only while
iterations happened to be fast.

### New features

**Sitting, dragging, and mounting from the saddle** (`ACT_SIT`, `ACT_DRAG`,
`connected_player.sitting/dragging`). Space is read once and sorted by
modifier in `main.nvgt`: Alt+Shift drags what you stand on (`DRAG_REACH`
0.5 m, the item then trails one step behind in `do_move`), Ctrl jumps, plain
space dismounts / gathers / mounts the active hand -- and the server decides
what mounting means, which is "sit first" unless seated. `session.active_hand`
is set by 1/2 and by the bag's Left/Right. A seated walk attempt sends a
`seated` state flag at step cadence; the client plays `player/bodymove`.
Enter is the door again.

**Log in without a password** (`do_log_in`, `set_account`, an Account
category in `options.nvgt`). The main menu's Log in uses the saved credential
or shows the author's error text; Set account signs in once to prove the
password and keeps the hash/salt, then leaves. `do_sign_in` is gone: nothing
in the game asks for a password except creating or setting an account.

**Sounds from the mine** (`tools/import_sounds.py`). 527 files copied and
renamed into our layout: 45 surfaces under `tiles/` with steps, `land`, `fall`
(the settling sound, used for sitting), `scuff` and `trip`; `player/` hurt,
bonebreak, mend, blackout, bodymove, drag, land; `items/get/<kind>` and
`items/draw/<kind>` with a client-side fallback to the generic set
(`with_fallback` in main); `vehicles/bike/tires_<surface>` picked by the
surface underfoot; `cooking/`, `fire/`, more `ui/` and `doors/`. Ambience
loops stayed selective: no weather system exists yet. The `falling` state
flag plays `player/fall` when a drop starts, as the author asked.

**Fall damage and broken bones** (`hurt`, `black_out`, `step_body`,
`ACT_HEALTH`). Landing speed is the one number: `-vz` at the moment of landing
in `step_physics`, and the bike's speed at the moment it throws you. Over
`SAFE_LANDING_SPEED` costs health per m/s; over `BREAK_SPEED` breaks the leg,
which doubles the walking cadence server-side (and client-side, so the client
stops asking for steps that will be refused), and refuses running, jumping and
mounting until `bone_mend_at`. Healing is silent (`H` asks) because a voice
every three seconds is the chatter aidocks/01 forbids. Zero health is blacking
out and waking at spawn with `RESPAWN_HEALTH`, not death — nothing yet exists
that death would take. Health and remaining mend ticks persist in the account
record; the mend is stored as ticks left, because the tick clock restarts with
the server. `notify()` now carries `health` and `leg` alongside `money`.

**Riding is server-side** (`shared/bike_physics.nvgt`, `step_riders`,
`ACT_MOUNT`/`ACT_DISMOUNT`/`ACT_RIDE`, `ACT_RIDING`). The bike physics moved
from `client/includes/bike.nvgt` to `shared/`, and the server ticks every
rider against the world: it probes the move each tick with `try_move`, tells
the physics whether it is blocked, and the physics decides jolt, bounce or
thrown. A thrown rider is `down_until` a tick and the bike is dropped as a
world item. The client sends a pedal tap reliably and held controls on the
intent channel (re-sent while held, so a lost release cannot leave the brake
on), and turns the event mask into sound in `client/includes/bike_audio.nvgt`
— a tire loop pitched by speed, a coast loop when freewheeling, one-shots for
the rest. Enter is now "use what is here": dismount, mount the rideable in a
hand, or the door — the server picks, because the client does not know which
items are rideable. Peers carry a `bike` marker so riders are heard as tires.
`rideable` is a new item affordance. Non-negotiable 2, delivered for the one
system that was client-side.

**Jobs** (`J`, `npc` statement `job`, `ACT_JOB`). A contract, not a minigame:
bring N of a resource, get paid. State (`job_npc/resource/count/pay`) is
server-side and persists in the plinfo record. Built from gathering, carrying
and money, which already existed — M6's done-condition.

**Cooking** (`step_cooking`, `data/items.txt` statement `cooks`, map
statement `heat`). A heatable container held at a heat source accumulates
`heat_ticks`; raw becomes cooked, cooked becomes burnt. Every stage is heard
(`notify` with a sound) and the start of the burn stage is a warning, so
burning is avoidable rather than a surprise — M7's done-condition. Time is on
the pan, so taking it off the heat pauses and putting it back resumes.

**Account records with empty fields** now survive a round trip: `string::split`
drops empty fields, so a blank job or inventory shifted every later field by
one. Empty fields are stored as `-` (`field()`/`unfield()` in
`accounts.nvgt`). Recorded in CLAUDE.md.

**Doors** (`server/includes/doors.nvgt`, map statement `door`). A SOLID area
that stops being solid when open — `unframe()`/`reframe()` on the
`coordinate_map_area`, the mechanism the reference uses. Enter toggles the door
in reach; the server checks reach against the door's nearest edge, applies it,
and broadcasts `door_update` so everyone hears it from where it is. aidocks/03
section 5, delivered.

**Ambience by place** (`client/includes/ambience.nvgt`, map statement
`ambience`). Boxes with looped sounds, sent with the world on join, played by
the client from its own position — the reference's `ambloop` shape.
Non-positional, because room tone is around you, not at a point.

**The bag screen** (`client/includes/bag_ui.nvgt`), on the reference's layout:
up/down browse, left/right into a hand, Delete drops, Enter describes, Escape
closes. Every outcome is the server's; the screen names an item and a verb.

**`drop` and `describe`** server verbs, and `bounds` in the map.

**`world` packet** on join: door positions and states plus ambience boxes —
the bulk transfer aidocks/05 section 3 reserved a channel for.

**NPCs with routines** (`data/npcs.txt`, `server/includes/npcs.nvgt`) — three
people, each with a schedule of hour-to-place stops they actually walk between,
several topics they answer on, and stock they trade. aidocks/04 quotes the
community thread on why one behaviour and one sound is not a character; a route
is the smallest thing that makes finding somebody worth doing. They share the
peer list with players, because to the ear there is no difference between
somebody walking past and somebody walking past.

**Money and trading** (`V` talk, `X` trade, `M` purse). Every part is decided
server-side: the client names an item and nothing else — it does not compute a
price, does not check the balance, and its opinion of either is never consulted.
Money persists with the account.

**Containers** (`P` to fill, `O` to open) — an affordance, not a type. Filling
one needs both hands, which is the constraint two hands exist to create and
what stops an inventory being a bottomless list. A held container keeps its
contents across being picked up and put down.

**Scan** (`R`) — names what is near and plays a positioned tick at each, so a
room is learnable without walking into its walls. Words say what, ticks say
where, and neither alone gives the shape. Answers the community complaint in
aidocks/06 section 5.

**The day cycle** — a full day per real hour, on the tick clock so no two
clients disagree. `C` says the time.

**Item kinds are data** (`data/items.txt`, `server/includes/items.nvgt`), same
verb-first syntax as the map. Flags are **affordances, not categories** —
`bulky`, `throwable`, `heavy` — per aidocks/03 section 8, so a cooking system
will ask for `heatable` rather than for a list of pans. An id the file has
never heard of still works and describes itself: the file adds detail, it does
not gate existence, or gathering a resource nobody wrote down would fail.

**Loose items in the world.** Dropped and thrown things stay where they landed
rather than evaporating — a world where putting something down destroys it is
one nobody puts anything down in. Reaching picks the *nearest*, not the first
found.

**Hands are server truth.** `1`/`2` put away or take out, `G` picks up from the
ground, `T` throws. A throw is stopped by whatever it hits, so nothing ends up
inside a wall, and heavy things travel 2.5 m rather than 8. Bulky items are set
down rather than bagged, which is the rule from the earlier bike work now
enforced by the server rather than by a client-side list.

**Map files** (`server/includes/mapfile.nvgt`, `server/map/starting.map`).
`verb param param ...`, space separated, `#` comments, one statement per line:
`tile`, `zone`, `wall`, `spawn`, `name`, `surface`, `gather`. Later statements
take precedence, so a file reads the way a map is drawn — broad ground first,
then what sits on it. A bad line is reported with its number and skipped, so
one mistake costs that line rather than the world.

**Gatherable ground** — a surface-to-resource dictionary declared *by the map*,
not in code, so a new gatherable is a line of map file. Dirt yields dirt.

**Gathering.** Space with both hands empty takes one from the ground beneath
you, on a 30-tick cooldown, heard as the surface it came from. Refused with a
reason rather than silently, since a key that sometimes does nothing and never
says why is indistinguishable from an unbound key. This is what Space was being
reserved for; jumping is Ctrl+Space.

**Inventory** (`server/includes/inventory.nvgt`), server-side and persisted to
the account. Counted rather than one entry per object — forty pieces of dirt is
a number, not forty things to read out. `I` speaks it.

**Sounds from the Python game**: `invopen`, `invclose`, `invcatchange`,
`invposchange`, `chat`, `kick`, and `playerbeacon` — which is
`playerbeken.ogg`, the sound the author named when asking for beacons. Beacons
now use it instead of `ui/tracking`.

**Server logging**, one file per day named for the date, so old logs prune by
name without being parsed. Sign-ins, departures, rank changes and failed
authentications, each with both the tick and the wall clock — the tick
correlates a line with the simulation, the timestamp correlates it with a
player saying "it happened around nine", and neither alone is enough. Appended
and closed per line rather than held open, so a server that is killed still has
everything up to the moment it died on disk.

**Rank commands** (`/promote`, `/demote`, and `/premote` as an accepted
misspelling). Admin-only, persisted to the account, announced to the target
with `ui/promoted` / `ui/demoted` — sounds that have been in the repo unused
since the first asset commit. A non-admin gets the same refusal whether or not
the named account exists, so the command cannot enumerate players. Every use is
logged with caller, target and tick.

Bootstrap admins come from `server/admins.txt`, not from a command, because a
bootstrap path through chat is a privilege-escalation path. That account cannot
be demoted in-game, so a server survives a staff argument.

**Joining a remote server.** Both account screens take a server address;
blank, `local` or `localhost` hosts your own. `host:port` is accepted, and an
unusable port falls back to the default rather than failing with a number
nobody can check by looking. Remembered between sessions. Single player and
multiplayer are the same code path — the only difference is whether the client
also starts a `game_server`.

**Remote players are heard walking.** Rendered six ticks (~100 ms) behind the
newest snapshot and interpolated between samples, per aidocks/05 section 5:
position jitter is far more noticeable through HRTF than the visual
equivalent, and a source that snaps between snapshots wobbles audibly. Never
extrapolated — overshooting and snapping back is the exact artefact this
avoids. Their footsteps use *their* surface, which now travels in the snapshot,
so someone on gravel sounds like gravel while you are on carpet.

**Function keys.** `F1` players online, `F2` ping, `F3` message of the day,
`F4` player beacons on/off, `F5` chat channel. All answers to questions, so all
`SPEECH_RESPONSE` and all interrupt.

**Chat channels by language.** A shared world with one channel means everyone
hears every language, and when chat is *spoken* that is worse than clutter on a
screen. Ten channels; you hear only your own. An unknown channel id falls back
to English rather than being honoured, so a modified client cannot invent a
private room. Persisted per player.

**Player beacons** (`F4`) — a positioned tone at each nearby player every 90
ticks. Off by default: useful for finding someone, tiring with a dozen people
around, which aidocks/06 says makes it a setting rather than a decision.

**Ping** comes from ENet's per-peer running average rather than being timed by
the game, which would only measure our own loop.

**Real networking.** `server/server.nvgt` is a standalone authoritative server
over ENet; `client/includes/session.nvgt` is a real socket client. Single
player starts the identical `game_server` in-process, bound to the loopback, so
there is no offline code path to drift out of step — aidocks/05 section 1, now
actually true rather than aspirational.

**Accounts moved server-side** (`server/includes/accounts.nvgt`), one encrypted
`<name>.plinfo` per player. An account only the client can see is not an
identity, it is a preference.

**Challenge-response sign-in.** `hello {name}` → `challenge {nonce, salt}` →
`auth {proof}` where proof is `sha256(hash + nonce)`. The password never
crosses the wire, the stored hash never crosses the wire, and a captured proof
is bound to a nonce that is never issued twice. Registration sends a
client-computed salt and hash, so the server stores credentials it has never
seen the plaintext of. An unknown name still receives a challenge with a
name-derived salt, so the handshake cannot be used to enumerate accounts.

**Chat**, on `/`, range-limited to 30 m and rate-limited server-side to one
line per 45 ticks. That limit is playability, not politeness: chat is spoken
aloud, so an unthrottled client is a denial of service delivered through the
accessibility layer.

**Peer awareness.** 20 Hz snapshots of nearby players, arrivals and departures
announced.

**Position persists.** Where a player stood is written to their account on
disconnect.

**The game boots and is playable** (`client/main.nvgt`). Main menu with Play,
Options, Changelog, Documentation, Test speakers and Exit; a walkable bedroom
with a bed and a wardrobe you cannot walk through; footsteps that follow the
surface; bumps heard from the direction they happened.

**Connection flow** (`client/includes/session.nvgt`) — signing in now joins the
world and spawns you rather than leaving a second "play" step. A `session`
state machine passes through connecting, joining and in-world, so the states a
real connection will announce already exist. `join()` returns everything needed
to start in one message: acceptance, motd, position, floor surface and the name
of the place. `poll()` is called every loop iteration and is shaped to drain
every queued event rather than one per frame — a lesson from the reference
implementation, whose netloop notes that one-per-frame made voice packets pile
up and arrive irregularly.

**Message of the day** — read from `server/motd.txt` at join time rather than
cached at startup, so an operator can edit it without a restart. Collapsed to
continuous prose before speaking, because the file's blank lines and hard
wrapping become nothing and mid-sentence pauses when read aloud. Spoken at
`SPEECH_RESPONSE`, so a key press still cuts it off — a player who has heard it
fifty times should not sit through a fifty-first.

**Accounts** (`client/includes/account.nvgt`, `account_ui.nvgt`,
`shared/account_rules.nvgt`) — create-account and sign-in forms, validation,
storage and sign-in. Rules live in `shared/` because the client checks them to
give live feedback and the server must check them again; if the two diverged,
an account could be created that the server then refused.

**Passwords are hashed, never stored.** Per-account random salt, SHA-256
iterated 12,000 times. NVGT exposes no PBKDF2 or bcrypt, so this is the
available approximation — noted in the file so it can be replaced if one
appears. The encrypted file protects against casual reading; the hash is what
protects a player who reused a password elsewhere.

**Encrypted settings file** — `settings.encryption_key` is set before
`setup()`, so the whole file is AES-encrypted. Verified against the real file
on disk: no password, no email, no account name, not even readable key names.

**Layered storage format** (`shared/secure_store.nvgt`) — AES-256, base64,
reversed, with `69` sprinkled through, as specified.

**Key generator** (`tools/generate_key.py`).

**Mixers** (`client/includes/mixers.nvgt`) — one per category, all children of
master, so the master slider moves everything without disturbing the balance.
Routing is derived from the logical sound name, so a new sound joins the right
group by being named correctly and there is no second table to keep in step.
Speech is deliberately not a mixer: it is spoken by the screen reader or
`tts_voice`, neither of which is in the sound graph, so that slider drives TTS
volume directly and correctly does nothing when a screen reader is in use.

**Test runner** (`tools/run_tests.py`) — runs every suite and reports assertion
counts. A suite that produces no verdict is reported as a crash rather than a
pass, because a compile error prints no summary line.

**Pack pipeline** (`tools/build_pack.py`, `tools/build_pack.nvgt`) — bundles
`client/sounds/` into `dist/sounds.opw`, ChaCha20-encrypted with the key from
`packkey.txt`. The Python side resolves the interpreter so nobody needs to know
where their NVGT lives; the packing itself is an NVGT script because
`pack_file` only exists inside the engine. Verifies its own output: reopens the
pack, counts the files, and confirms a wrong key is rejected. 191 files,
55.6 MB. `tests/smoke_pack.nvgt` proves sounds decode straight out of the
encrypted pack via `sound_default_pack`.

**Server seam** (`server/server.nvgt`, `shared/protocol.nvgt`) — the client
sends an `intent` and receives a `world_response`; it decides no outcome
itself. Movement speed lives server-side, so the client sends a *direction*
and the server owns the distance — a client claiming a nine-metre step gets
the same 0.023 m as everyone. In-process for M1, per aidocks/05, so the
boundary is exercised from the first milestone rather than retrofitted.

**World model** (`server/includes/world.nvgt`) — zones and collision on
`coordinate_map`, with areas carrying a name, a bump material and a floor
surface. `describe()` gives the "your bed" / "your bedroom" behaviour from the
original prompt directly out of `get_area`'s proximity distance.

**Menu wrapper** (`client/includes/ow_menu.nvgt`) — our sounds and settings
applied once, `monitor()` driven from our own loop so the tick clock keeps
running, spacebar to repeat with position, and page up/down for music volume.
Also reads a text file as a flat menu, one line per item, which is how the
changelog and readme are read in game.

**Test speakers** — plays a sound at each point around the listener and names
it, so headphone orientation and HRTF can be checked before playing.

**Bike system** (`client/includes/bike.nvgt`) — ported from WeldrynWars'
`bike.py`, converted from variable delta-time to our fixed tick so rates cannot
differ between machines. Tap-to-pedal on a 21-tick cooldown, coast and brake
decay, turning permitted at zero speed, 45-degree snap on release, and a tire
pitch that glides toward its target rather than stepping. Position broadcast is
every 3rd tick, which is the 20 Hz snapshot rate `aidocks/05` specifies.

**Crash severity.** Below `BIKE_THROW_SPEED` (8 m/s) a crash bounces the rider
back at half speed and they stay mounted. At or above it, `BIKE_EVENT_THROWN`
fires: speed and bounce both zero, `thrown` is set, and `down_ticks` scales from
120 to 240 with impact speed. The caller dismounts, puts the player prone for
that long, and drops the bike as a world item. Requested by the author for
realism, and it makes speed carry a real cost.

**Hands system** (`client/includes/hands.nvgt`) — ported from Vengeance of the
Mocking Jay. Two hands plus a separate `drawn` item, single tap to draw, double
tap within 12 ticks to stow, a describe key, and re-validation of held items
against the inventory so an item that left the bag cannot stay in a hand.
Adapted to server authority: `tap()` returns intent rather than mutating state,
and `reject()` restores a hand the server refused.

**Bulky items.** `BULKY_ITEMS` marks things that cannot go in a bag. Double
tapping a bulky item returns `"drop"` rather than `"stow"`, so a bike is put
down and picked back up with a hand. A list rather than a volume system,
because one honest list beats an invented volume model nothing else uses yet.

**Input mode stack** (`client/includes/input_modes.nvgt`) — one mode owns the
keyboard; bindings only fire when their mode is on top. `MODE_GAMEPLAY` is a
floor that `pop()` will not remove. Every press interrupts speech. Modifier
guards are applied once here rather than at each binding.

**Options screen** (`client/includes/options.nvgt`) — four categories via
`create_tab_panel` plus `create_subform`, following the pattern in Vengeance of
the Mocking Jay's `game_settings.nvgt`. Nothing applies until Save.

**Settings persistence** (`client/includes/settings_store.nvgt`) — one place
defines every key and default. Voice settings reuse `tts_dump_config()` from
`speech.nvgt` rather than reimplementing a voice picker.

**Speech output** (`client/includes/output.nvgt`) — `say(text, priority)` over
`speech.nvgt`. Ambient is dropped rather than queued while anything higher is
speaking; response and critical always interrupt. History buffer capped at 300,
newest first.

**Sound resolution** (`client/includes/sounds.nvgt`) — logical extensionless
names, variant sets discovered at load, never assumed. Matching is
`^<base>[0-9]*$`, not a prefix glob.

**Fixed timestep** (`shared/tick.nvgt`) — 60 Hz derived from absolute elapsed
microseconds, bounded catch-up, stall reporting.

**Player name validation** (`server/includes/playername.nvgt`) — the single
place a name becomes a path.

**Bike audio** — six sounds under `client/sounds/vehicles/bike/`, taken from
WeldrynWars and renamed to the project convention (`bike_pedel` → `pedal`,
`Bike_TiresConcrete` → `tires_concrete`).

### Changes

**Saved sign-in.** The reference keeps `player_name` and `password` in its
encrypted data file and logs in with them directly; the main menu now offers
"Sign in as <name>" with no prompt. What is saved is the challenge-response
hash and its salt, not the password — the same one-press result, and a leaked
settings file gives up the game account rather than a password somebody also
uses elsewhere. A refused saved credential is forgotten and the form offered,
rather than failing identically every launch. "Forget the saved sign-in" is on
the menu.


**Escape signs out.** Confirm unless Shift, `bye` to the server, offline, main
menu — the reference's model. Before, it returned to the menu with the session
still alive behind it, and the menu grew a "Sign out" item to compensate.

**Hand keys are the reference's:** one tap announces the hand, a double tap
within 12 ticks puts away (or sets down, if bulky). Items reach a hand from the
bag screen, which is where you can hear what you have.


**Movement is stepped, by the author's decision.** A press is a whole
`STEP_LENGTH` step, immediately; holding repeats at `WALK_STEP_TICKS` (15) or
`RUN_STEP_TICKS` (10). The server enforces the cadence so a client asking sixty
times a second still walks at four steps a second. This reverses the continuous
model aidocks/03 chose from the community thread; the reversal and the reason
are recorded there and in aidocks/06. Constants in `shared/movement.nvgt`.

**Wall bumps run at walking pace.** A blocked step is gated by the same cadence
as a taken one, so walking into a wall bumps once per step interval. Before,
the bump was ungated and played once per loop iteration.

**Turning announces the heading** (`dir_to_string` from NVGT's `rotation.nvgt`),
spoken from the locally predicted facing so it is immediate. `F` repeats it.

**Message history navigation** — `,` / `.` step through what was said, Shift
for the ends, Alt+`.` copies. The nav tick pans and rises with position. Taken
from the reference's buffer keys, on our single history.

**`dlg()`** (`client/includes/dialog.nvgt`) — a message that waits, repeats on
any arrow, copies on C, dismisses on Enter or Escape. Shaped after the
reference's `dlg`, but it pumps the session while open so an in-game dialogue
does not drop the peer. Connection failures use it now.


**Two player classes, server master.** `server_player` holds the truth —
position, velocity, whether the feet are on the ground — and `client_player`
mirrors it, writing those fields only from a server response. The client also
carries what the server has no reason to know: distance since the last
footstep, what was last announced, the current surface. Those are questions
about one player's ears, would be pure overhead in a server holding a thousand
of them, and must never be part of a snapshot.

**There is no pause menu, and the readme no longer claims one.** The world is a
server the client is connected to and keeps running regardless, so pausing is
not something a client can ask for. `Escape` leaves the world and returns to
the main menu.

**Walking is faster.** 3 m/s, set so a 0.75 m step lands every 250 ms as
requested — measured at exactly 250 ms. Running is 4.5 m/s. Worth knowing that
the community thread calls a fixed 200 ms step "excessively fast by human
standards and very mechanical [...] in a life simulation game, almost
unacceptable", and 250 ms is close to that. One constant to change if it feels
wrong once there is a world big enough to judge it in.

**Movement is continuous, not stepped.** An earlier draft specified discrete
stepping on a tick interval, which reproduces the choppiness the community
thread complains about. Position now advances by `speed * TICK_SECONDS` and
footsteps fire on distance travelled.

**HRTF is a toggle**, defaulting on, rather than always-on and unexposed.

**Flat menus are the default**; `audio_form` is reserved for genuinely
multi-control dialogues.

**Tile step sounds renamed** from `step1.ogg` to `1.ogg`, so all four surfaces
read the same way.

**`dist/` is tracked**, not ignored. It holds `changelog.txt` and `readme.txt`,
which the in-game menus read at runtime — ignoring the whole directory would
have shipped a game whose documentation menus were empty.

### Changed from the brief

**The `69`s are inserted at a fixed stride, not at random positions.** base64's
alphabet includes both `6` and `9`, so `69` occurs naturally inside real
encrypted data. Stripping every `69` on the way back out would delete
characters that were part of the payload and corrupt the file — random markers
cannot be distinguished from the data they sit in. A fixed stride makes removal
positional rather than pattern-based, which round-trips exactly and looks the
same to anyone opening the file. Proved with a payload consisting of nothing
but `69`s.

### Bug fixes

**`B` had been silent since the builder moved onto ctrl+B** (`game_loop.nvgt`).
`key_pressed()` is **consuming** -- NVGT clears the flag inside the call
(`src/input.cpp:179`) -- so the second question about one key in one iteration
always answers no. B had two handlers, the ctrl+B check ran first, ate the
press, and left B permanently dead. Nothing about that is visible in the code:
both lines look like ordinary independent tests. The press is read once into a
local now and the modifiers decide which handler it was. Recorded in CLAUDE.md;
it is the same class of trap as the `&in` one.

**Ctrl+B did nothing, and said nothing about why.** It was refused correctly --
the account asking had no rank -- but the previous commit made a non-admin's
request answer with *silence*, on the reasoning that naming the builder tells
somebody it exists. That is indistinguishable from a key that is not bound,
which is exactly how it looked to the developer whose own account had no rank
yet, and it hid nothing anyway: `do_build` has always refused a non-admin out
loud. It now answers with the same words.


**Following something now stops when you get there** (`step_tracking` in
`gs_tracking.nvgt`). The beacon kept sounding at a thing you were standing on,
which is the game failing to notice you arrived. The server checks the
distance on every ping and, within `TRACK_ARRIVED` (1.5 m — the same reach you
pick something up from), clears the tracking and sends `arrived`; the client
stops the loop and says where you got to. Arrival is decided server-side
because it is the half that knows where both of you are.

**And the server now pushes where the tracked thing is, every 700 ms**, rather
than only when `N` is pressed — `TRACK_PING_TICKS`, straight from the
reference server's `playerloop()`. That is the part that makes following work:
a beacon the client only moves on a key press points at where the thing *was*.
A `ping` says nothing; something speaking every 700 ms would be unusable.
`track_position()` is now the single lookup behind the ping, the distance key
and arrival, so they cannot disagree about where something is. A followed thing
that stops existing sends `lost`.

**The bag opened on a timer instead of on the answer** (`bag_ui.nvgt`,
`service_pending_answer` in `game_loop.nvgt`). `open()` asked for the list and
then spun for twenty iterations before opening with whatever had arrived. On
the loopback that is invisible; on anyone else's server it opens a bag that is
empty or one edit stale, and it freezes the client — footsteps, other people,
everything — for as long as it waits.

Vengeance of the Mocking Jay does not do this anywhere: its client sends
`{"action":"inventory"}` and returns, and `netinventory_open` syncs the list
and opens the screen. Ours now matches — a key press only asks and records what
it asked for; `service_pending_answer()`, one call an iteration, opens the
screen when the answer lands. The bag, both trackable menus, who-is-nearby and
trading were all on the blocking pattern and are all converted; `await_reply`
is gone. `ANSWER_PATIENCE_TICKS` (3 s) is not a wait — it is when the client
admits the answer is not coming.

**Opening the bag played its open sound twice and read the whole bag out over
the item it was announcing** (`ACT_CARRYING` in `session.nvgt`). That handler
queued a notice carrying the `ui/invopen` sound, so every inventory answer
sounded and spoke -- and since the server sends one after every pickup, drop
and gather, each of those recited the entire bag on top of its own line.
`ACT_CARRYING` is an answer, not an event: it is stored now, and whoever asked
for it presents it.

**The bag screen browsed a stale list after using a hand** (`do_hand` in
`gs_hands.nvgt`). Taking something out into a hand, or putting it back, changed
`p.carrying` server-side and sent only `ACT_HANDS`, so the open bag still
offered an item that was now in your hand. Both paths call `send_inventory`.

**Everything picked up goes to the bag, including the bike.** The `bulky` flag
sent big things into a free hand instead and refused the pickup when both were
full -- one rule became two, and which applied was invisible until it happened.
`ITEM_BULKY`, `item_kind::bulky` and `catalogue::is_bulky` are gone along with
the flag in `bike.json` and `box.json`; picking something up can no longer be
refused. Getting on the bike is now the same two steps as using anything else.

**Gathering sounds like the thing you took, not like a footstep**
(`do_gather`). It played `tiles/<surface>`, which is the walking sound: taking
dirt was indistinguishable from stepping on it, and said nothing about what you
now had. Now `items/get/<resource>`, which falls back to the generic pick-up.

**The tracked thing is a loop where it is, not a tick per press**
(`place_tracking_beacon` in `game_loop.nvgt`, `world_audio::move_loop`). Each
answer used to come with a one-shot at the thing, which put the whole burden of
navigating on pressing `N` repeatedly -- between presses there was nothing to
walk towards. Choosing something now starts a quiet loop at it that lasts until
you stop following; `N` is words only. Every answer repositions the loop
through `sound_pool::update_sound_3d`, so following something being carried off
keeps up as fast as you ask.

**`smoke_ride` pumped by iteration, not by tick.** Its pedal gap was exactly the
cooldown at 5 ms per iteration and drifted far past it when the loop took
12 ms, so the bike coasted down between pedals. `pump_ticks` waits on
`srv.tick` instead.

**The client would not start.** `session` initialised a member from
`DEFAULT_CHANNEL`, a `const string` in another file, and AngelScript does not
guarantee that is ready when a global object is constructed — so
`session::session()` threw *Null pointer access* and global initialisation
failed. The member is empty now and resolves through `effective_channel`.

Every test passed throughout, because they all declare a session as a **local
inside `main()`**, constructed long after globals are up. Only the real
client's file-scope `session link;` took the failing path.
`tests/smoke_globals.nvgt` now declares everything at file scope for exactly
that reason.

**`B` said nothing outside a defined room.** `describe()` returned an empty
string wherever no area covered the player, which is the silent cousin of the
"unknown area" other games show — and worse, because silence is
indistinguishable from the key not working. A map now names itself
(`world.default_zone`, `default_surface`) and specific zones override it where
they apply. At the new 250 ms pace you leave the 5×4 starting room in about two
seconds, so this was constant.

**Volume sliders read backwards.** They ran −100 to 0, which is the mixer's
decibel scale, not something to hand a player: the slider went the wrong way and
"volume minus forty" means nothing spoken aloud. They are 0 to 100 now, converted
at the boundary by `db_to_slider` / `slider_to_db`.

**A missing or changed data key now says so.** If `datakey.txt` cannot be found,
or the file on disk has content but decrypts to nothing, the game says so at
startup instead of presenting what looks like a first run and then overwriting
the old file. This is the most likely cause of an account appearing not to
persist — the store itself was verified to survive a restart across separate
processes, so a silently unreadable file is the remaining explanation.

**You could walk in mid-air.** Movement intents were accepted while airborne,
so a jump became a way to stroll around off the ground. Refused now, and
refused rather than ignored so the client does not run its footstep
accumulator on a step that never happened. Jumps instead carry the horizontal
velocity they left the ground with, so a running jump travels about 2.4 m and a
standing one lands on the spot.

**Space no longer jumps.** It is reserved. `Ctrl+Space` is the only jump
binding, and requiring Ctrl rather than merely permitting it is what keeps
Space free.

**Roughly two thirds of key presses were being dropped.** The game loop had
`if (ticks == 0) continue;` before its input handling, so input was only polled
on iterations where a simulation tick had elapsed. `key_pressed()` is
edge-triggered against the last `refresh_window()` that `wait()` performs, so a
press landing on a tickless iteration was gone by the next check. Measured at
63% of iterations. This is why `B` appeared not to announce anything — it
worked about one press in three, which reads as broken. Input is now polled
every iteration; only the simulation is gated on ticks.

**Jumping did not exist.** It was in the keymap and never implemented, so
neither Space nor Ctrl+Space did anything. Now server-side: 4 m/s upward under
9.81 gravity, giving roughly 0.8 m of height and 47 ticks in the air. Landing
plays the surface's `land` sound, or its `fall` sound above 6 m/s, so how hard
you came down is audible. A second jump in mid-air is refused rather than
silently ignored.

**Ctrl+Space would have been swallowed even once implemented.** The modifier
guard that keeps Ctrl+F out of the gameplay bindings also blocked the author's
Ctrl+Space alias. That binding now allows modifiers explicitly while still
rejecting Shift and Alt.

**Menus announced nothing on opening, and pressing up did not reach the last
item.** One cause: `menu.nvgt` defaults `focus_first_item` to false, leaving
the list position at -1. With nothing focused the intro has no item to
announce, and an unfocused list is not *at* a boundary, so the wrap handler
that sends up to the last item never runs. `ow_menu` now sets it before adding
items, since `add_item` passes it through as `add_list_item`'s
`focus_if_first`. Regression test in `tests/smoke_menu.nvgt`.

**`coordinate_map` inflated every area by a metre.** It is written for integer
tile coordinates and hardcodes a `+1` border on each max bound
(`map.cpp:210`), so in metres a wardrobe 1.2 m away was blocking a player
walking past it. `world::add()` now stores `max - 1`, which makes the engine's
test exactly `[min - d, max + d)`. Found by an integration test reporting 39
blocked ticks in open floor.

**`&out` silently discarded every response field.** `fill_position(world_response&out)`
default-constructs its parameter on entry, so `r.accepted = true;` followed by
`fill_position(r)` threw the flag away along with every blocker field. Every
response looked refused and nothing was ever reported as blocked. Now passes a
handle.

**Menu sounds were silent** — `ow_menu::init()` was never called from `boot()`,
so `menu.nvgt` had no sound names to play.

**Tick rate was 4% fast.** `TICK_MS = 1000 / TICK_RATE` is `16` in integer
arithmetic, giving 62.5 Hz. `tick_clock` now derives the target tick from
absolute elapsed microseconds, which cannot drift. Measured 179 ticks over
three real seconds where an accumulator gives ~187.

**Generated-audio ignore rule swallowed real assets.** `client/sounds/**` was
gitignored on the assumption all audio would be generated placeholders. The
first 15 authored sounds were silently not committed.

**Engine facts corrected.** `sound_global_hrtf` is a read-only property with a
separate `set_sound_global_hrtf(bool)` function, not an assignable global;
`pack_file` not `pack`; pack encryption is ChaCha20 not AES-GCM.

### Notes for contributors

Reserved words that are not obvious: `sound` (a registered type), `in` and
`out` (parameter modifiers). NVGT registers no `PI` — use
`shared/mathutil.nvgt`. `round()` takes a precision argument.

Bundled dialogues such as `tts_config()` own their own loop and do not return
until dismissed; in-game forms must be driven from our loop or the ENet peer
times out.

## Phase 4 — the C# client plays (this change)

- New client screens: main menu, sign-in, create-account, options,
  changelog, test speakers; online play over the Phase 3 encrypted
  UDP link, or the same server hosted in-process for playing alone.
- Screen-reader-style forms are now an engine system
  (`OpenWorld.Engine/Forms/AudioForm`): speech-only controls that
  announce like NVDA ("Account name, edit, blank", "Password, edit,
  protected", "list, item, 2 of 3, selected", "check box, checked"),
  with localisable role words, character echo, and validation that
  moves focus to the field that is wrong. Birthday uses three lists
  whose day list rebuilds per month, as before.
- The world keeps pumping under every menu and form.
- Remote players render through a snapshot interpolator
  (`RemoteInterpolator`, 100 ms delay buffer) instead of teleporting
  between 20 Hz updates.
- Session cryptography moved into `OpenWorld.Shared`: one ECDH +
  AES-256-GCM implementation shared by client and server.

## Phase 5 — data cut-over and the full form control set (this change)

- Settings rewritten: AES-256-GCM only, legacy import once, wrong-key
  settings reported instead of overwritten; saved sign-in stores a
  password hash + salt, never a password, and can sign in by itself.
- Old account files open once in the new server and are rewritten
  encrypted in place; `OpenWorld.Packer rekey-players` rotates keys.
- `sounds.owv` packing tool (`OpenWorld.Packer pack/list`); the client
  opens the vault when no loose sounds folder exists.
- Forms gained sliders, radio groups, combo boxes, read-only and
  multi-line edits, and F1 help per control — all speaking like a
  screen reader; the options screen is built from them.
- Loose `datakey.txt`/`packkey.txt` are formally retired (compromised
  by history; honoured once with a warning, removed in Phase 7).

## Phase 6 — parity sweep: hands, crafting, cooking, fire, survival, riding (this change)

- Two hands with real weight (steps slow as you carry), take out /
  stow / throw; crafting from the recipe files; cooking at heat;
  lightable, feedable fires; thirst/hunger/dirt/wetness that persist
  and can black you out; simplified riding; the spire sweep sense.
- Measurement settings: distances in metres, centimetres, feet and
  inches, or coordinate units; weights in kilograms or pounds. The
  world never changes — only how numbers are spoken.
- Your own footsteps now play at the key press (local feedback); the
  server's answer follows.
- aidocks/00-06 swept heading-by-heading against the C# code; the
  remaining gaps are listed in MIGRATION.md.

## The random interesting phase (this change)

Yes, that is what the development phase was called. It removed every
simplification the parity sweep had admitted:

- Containers are real objects: a pan holds things, cooks what is
  inside it, and burns them if left, with a warning first. Putting
  in and taking out follow the original two-hands order.
- Riding runs the measured vehicle model: pedal boost, coasting and
  braking decay, crash bounce, and being thrown at speed. One
  deliberate deviation: you may also mount standing beside a vehicle.
- The Builder (staff, F2): a plain-language, form-based builder for
  items, people, recipes, map lines and world rules. Everything
  content-shaped on the server is a data file, and the Builder writes
  those files and loads them live.

## Phase 7 — migration complete (this change)

- Every NVGT/AngelScript file is deleted: 103 scripts, the old test
  suite, the NVGT build/test/key tooling, and the NVGT-based docs.
  `ARCHITECTURE.md`, `CLAUDE.md` and `CONTRIBUTING.md` were rewritten
  from the C# code; `aidocks/` is removed.
- Loose `datakey.txt`/`packkey.txt` are deleted; keys come from the
  environment (`OPENWORLD_DATA_KEY`, `OWV_PASSPHRASE`).
- Verified: `git grep -i nvgt` outside this changelog and
  `MIGRATION.md` returns nothing. The rewrite is finished: engine,
  server, client, builder and data tools are all C#.

## Online players, private messages, mute and block (this change)

- F1 in-world opens the online players form: a list of everyone
  online (arrowing selects, like a list box), a Mute check box, a
  Block check box, a Private message button, and OK/Cancel. Changes
  only take effect on OK; Cancel throws them away.
- Muted players can still send you private messages, but they wait
  silently and are all delivered, in order, when you unmute. Blocked
  players cannot send them at all, and the sender is told "You have
  been blocked by X." Both lists persist on the account.
- OK and Cancel in every form now also answer to keyboard shortcuts:
  Alt+O and Alt+C. The shortcuts are a global engine property
  (`FormShortcuts`) and can be changed in one place — or overridden
  per form — and every screen in the game follows.

## F-keys: server info, ping, player beacons; quieter routine speech (this change)

- F3 pings the server and speaks the round-trip time; F2 speaks
  server uptime, players online, and kilobytes/megabytes sent and
  received since startup — nothing a player should not see (no
  names, addresses or accounts). The Builder moved to F8.
- F4 toggles player beacons: a repeating tone at each nearby
  player's position (`players/beacon`, once a second), spoken as
  "Player beacons on/off", remembered in settings. The beacon sound
  is not in the sounds folder yet — `docs/sounds to be included.md`
  lists it, and every other code-referenced-but-missing sound, with
  the exact folder each belongs in.
- Routine chatter cut: sitting/standing is a sound, never speech;
  a sound rides a server announcement only when it is marked
  important (blackouts). Being told about nearby items "in case you
  wanted to pick them up" was already covered by the tracking and
  nearby keys — nothing announces it unprompted now.

## Legacy audit: the old code read line by line, differences fixed

- Stand/sit sounds corrected to the originals (surface fall to sit,
  custom `player/stand` to stand), heard by others nearby.
- Verbs the port was missing are implemented: jump/falling, climbing,
  dragging, giving, NPC trade prices and selling, NPC jobs, tracking,
  item description, dirtiness — with the original refusals
  ("Stand up first.", "Not on that leg.").
- Damage mathematics corrected to the original body model (safe
  landing 6 m/s, 80 health per m/s over, leg breaks at 9 m/s, six
  minutes to mend, heal 10 per 3 s; bike crash 100 + 50/m/s).
- `docs/legacy-audit.md` records what was fixed, what is equivalent
  by design, and what is still open (NPC shops/barter, unbuild,
  roaming camera) — in the open, not swept away.

## The Equalizer phase

The old game's whole source was inventoried file by file and read
against the port; `docs/legacy-audit.md` is the ledger. Equalised:
slash chat commands (/pm /r /give /heal /bone /promote /demote with
the original silent-swallow rule), the 45-tick chat throttle, NPC
sells/buy/barter/give and persisted job contracts, the full tracking
system (server-held targets, follow lists, 700 ms pings), underfoot
crushing, walking off edges and falling, the original game-clock
phrasing, NPCs in nearby, and the original client key bindings
(Enter talks, T hands together, X trade, J work, slash chat, M/K/Y/N
following). Two documented non-equalities remain by design: F1-F4
keep the meanings assigned in this project, and the crypto is
stronger than the old game's rather than equal to it.

## Build workers: build.sh and build.bat

- Two interactive scripts at the repo root do the whole build dance:
  check for the .NET 8 SDK, offer to install it (winget or Microsoft's
  install script on Windows; ~/.dotnet user install on Linux/macOS),
  verify it, then a numbered menu: check the code, check + run tests,
  build the game, or all three.
- "Build the game" publishes a ready-to-run copy into dist/OpenWorld/
  (self-contained game exe, dedicated server under host/, world data,
  readme/changelog, and the sounds as a loose folder or additionally
  packed into the encrypted sounds.owv via OpenWorld.Packer).
- Fixed on first outing: the shell script's prompt text was captured
  into the answer variable, so no menu choice ever matched and the
  menu looped forever. Prompts now go to the terminal, answers to a
  variable, and end-of-input quits cleanly. End-to-end verified with a
  shimmed dotnet (the sandbox has no SDK).

## CI: GitHub Actions workflow

- `.github/workflows/build.yml` (staged at
  `docs/github-actions-build.yml` — the Arena GitHub App token lacks
  the `workflows` permission, so the workflow file itself must be
  pasted into `.github/workflows/` once by a human): every push and
  pull request builds the whole solution and runs the test suite on
  Linux and Windows; pushes to `main` also publish and upload a
  playable `dist/OpenWorld/` copy per platform — the compile gate the
  sandbox could never provide.
