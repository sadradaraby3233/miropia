# server

The authoritative half of openworld. It owns the world.

Every system with state lives here: movement validation, zones, objects, NPCs,
dialogue, economy, jobs, cooking, building. The client asks; the server decides.

**Single-player is not a separate mode.** It is one client connected to a server
running in-process via `network::setup_local_server`. The code in this folder
does not know or care whether the client is local or across the internet. That
is the whole point — see
[aidocks/05-networking.md](../aidocks/05-networking.md#1-the-decision-that-has-to-be-made-now).

## Rules

- **Assume the client is hostile.** Not because attackers are expected, but
  because assuming otherwise makes cheating trivial and the fix expensive later.
  Validate every intent: is this move possible in one tick, can this player
  afford this, do they actually hold that item.
- **Never trust local data.** `sounds.opw` is ChaCha20 with a key that ships in
  the binary — obfuscation, not security
  ([01](../aidocks/01-audio-output.md#what-this-means)). No authority decision may
  depend on a client having been unable to read or edit its own files.
- **Simulate at 60 Hz, broadcast at 20 Hz.** The server tick is the
  authoritative clock; snapshots carry `tick_count`
  ([03](../aidocks/03-world-model.md#1-the-tick)).
- **No wall clock.** Ticks only.

## Layout

    server.nvgt        entry point
    includes/          server-side includes
    items/             one JSON file per kind of thing
    npcs/              one JSON file per person
    recipes/           one JSON file per recipe
    map/               the world, parsed here and distributed to clients
    players/           one <name>.plinfo per player, encrypted (not committed)
    logs/              one file per day (not committed)
    motd.txt           spoken on connect
    admins.txt         bootstrap admins, one name per line

`players/` and `logs/` hold local state. No administrator names, keys or
account files are shipped. `admins.txt` is an optional ignored local file.

**Content is a file each, and it lives here.** Items, people and recipes are
one JSON file apiece so two authors adding two things touch two files and never
collide, and a file that will not parse is one broken thing reported by name
rather than a broken world. It is under `server/` because content is the
authoritative half's — the catalogue and the people are never sent to a
client.

Each `.plinfo` holds everything the game stores about a character — health and
stats, inventory, currency, rank, position, death count. See
[players/README.md](players/README.md), which covers two things that bite
later: player names become filenames and must be sanitised before they touch
the filesystem, and they must be lowercased on disk or Windows and Linux
servers disagree about whether two accounts are one.

### Running it

    nvgt server/server.nvgt

Listens on loopback UDP 37337 in this preview. Needs a local `datakey.txt`
in the repo root to read and write
account files. `admins.txt` lists bootstrap admins, one name per line, `#`
starts a comment — those accounts are admin whenever they sign in and cannot be
demoted from inside the game, so the server is always recoverable.

Logs go to `logs/<date>.log`, and reading a clock there is deliberate: a log
entry is a statement about the real world, not a simulation event.

### Things the loop does on a clock

Alongside the simulation, `poll()` runs a few jobs on a timer:

- **Every 700 ms per follower**, the tracked thing's position goes out, and
  arrival is checked (`step_tracking`).
- **Thirty seconds after connecting**, a peer that never signed in is dropped
  (`drop_silent_peers`). Otherwise opening a socket and saying nothing holds
  one of the host's connection slots for ever, for the cost of one packet.
- **Every sixty seconds**, every player who is playing is saved
  (`persist_all`). Accounts used to be written only on sign-out, so a crash
  lost the evening. Each save is wrapped separately, because one account with a
  bad file used to abort the sweep and silently unsave everyone after it.

Account files are written to one side and renamed into place. Opening the real
file truncates it before a byte is written, so a process that died mid-save
left a zero-length account — survivable at one write per session, not at one a
minute.

### When a wall clock is correct

Log lines carry both the tick and the time of day, and that is deliberate: a
log entry is a statement about the real world, not a simulation event. Bans,
when they exist, will be the same — a player banned for 24 hours expects 24
real hours whether or not the server was running. Ticks are for gameplay.
