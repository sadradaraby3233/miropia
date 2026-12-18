# server/map

The world, owned by the server and parsed by it at startup
(`OpenWorld.Server` `MapLoader`), then distributed to clients. The
server is authoritative over the map for the same reason it is
authoritative over everything else: a client that can edit its own
map can walk through walls. Clients never load a map from their own
disk.

## The format

One statement per line, space separated, verb first. A `#` starts a
comment to the end of the line; blank lines are nothing. Every number
is a whole count of 50 cm units. Two opposite corners, then height:

    tile    x1 y1 x2 y2 z1 z2 surface [name]
    zone    x1 y1 x2 y2 z1 z2 surface name...
    wall    x1 y1 x2 y2 z1 z2 material [name]
    door    x1 y1 x2 y2 z1 z2 material name...
    doorway x1 y1 x2 y2 z1 z2 name...
    platform / heat / shower / sign / ambience / music_zone  (same shape)

Plus, without corners: `general <surface> <name...>`,
`bounds <maxx> <maxy> <maxz>`, `spawn <x> <y> <z> [facing]`,
`item <kind> <x> <y> <z>`, `music <track> [volume] [pitch]`.

Malformed lines are reported and skipped — one bad line costs that
line, not the world. Loading ends with a walkability probe: every
room needs a standing tile and every door must be passable when open.
Doorways without an explicit statement are generated at doors and
named from the zones on both sides.

`starting.map` is the worked example. Staff can add lines in-game
from the Builder (F2 → "Part of the map"), which appends the line
here and stands it up in the live world at once.

## Eastgate and the hospital

The Eastgate city district and Eastgate General Hospital are seamless parts
of `starting.map`. Existing west-side coordinates are unchanged. From the
bedroom exit, go north to the signed road and follow it east to Main Street.
Turn north onto Hospital Avenue and cross the civic plaza to the main doors.
The west-side emergency doors connect directly to the hospital cross-corridor.
Use Space beside a door to open it or on a sign tile to read it. The rooms
and both entrances are at ground level.
