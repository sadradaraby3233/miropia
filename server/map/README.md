# server/map

The world, owned by the server and parsed by it at startup, then distributed to
clients.

The server is authoritative over the map for the same reason it is
authoritative over everything else: a client that can edit its own map can walk
through walls. Clients receive what the server sends and never load a map from
their own disk.

Content is data, not script — see
[aidocks/03](../../aidocks/03-world-model.md#9-data). Zones become
`coordinate_map_area` entries with a name, bounds, rotation, priority and
flags, which is exactly the shape `add_area()` takes.

## The format

One statement per line, space separated, verb first. A hash starts a comment to
the end of the line, and a blank line is nothing. `mapfile.nvgt` is the parser
and its header is the reference; `starting.map` is the worked example.

**Every number is a whole count of 50 cm units.** x 5 is 250 cm, x 6 is 300 cm,
and there is nothing in between. There are no fractional coordinates in a map,
and a line that writes one has said something the world cannot represent.

**Every map begins with its general zone**, which is what this place is called
and what the ground is made of everywhere nothing more specific says otherwise:

    general carpet your bedroom

It is not a fallback for when something has gone wrong -- it is the bottom of
the hierarchy, and it is why standing anywhere at all has an answer. Where you
are is decided in one order, most specific first:

1. the doorway of an actual door, if you are standing in one
2. a staircase, because being on one is somewhere to be
3. the nearest solid thing within a tile -- "your bed", "a wardrobe"
4. a zone -- "your bathroom"
5. the general zone

A doorway is announced only where a door was declared, and only over that
door's own tiles. Ordinary floor beside a door is the room, not a threshold.

Everything with a shape is **the footprint first** -- two opposite corners of it
-- **then how far up it goes**. Either corner may come first and either end of
the height may; the parser sorts each pair. Bounds are inclusive: an area from
3 to 5 is three tiles, 3, 4 and 5.

The x and y values are together because that is the shape a person holds in
their head. A room is a floor you can walk, and how tall it is comes after; read
aloud, which is how a map gets checked in a game with nothing to look at,
"three four to nine eight, one to six" is a sentence you can follow.

    verb  x1 y1 x2 y2  z1 z2  [what it is made of]  [name...]

    tile       x1 y1 x2 y2 z1 z2 surface [name]
    zone       x1 y1 x2 y2 z1 z2 surface name...
    wall       x1 y1 x2 y2 z1 z2 material [name]
    door       x1 y1 x2 y2 z1 z2 material name...
    doorway    x1 y1 x2 y2 z1 z2 name...
    heat       x1 y1 x2 y2 z1 z2 name...
    shower     x1 y1 x2 y2 z1 z2 name...
    platform   x1 y1 x2 y2 z1 z2 surface name...
    sign       x1 y1 x2 y2 z1 z2 text...
    ambience   x1 y1 x2 y2 z1 z2 sound [volume]
    music_zone x1 y1 x2 y2 z1 z2 track [volume] [pitch]

And the few that are not boxes:

    general surface name...   -- required, and first
    bounds  maxx maxy maxz
    spawn   x y z [facing]
    item    kind x y z
    music   track [volume] [pitch]

## Why corners rather than ranges

This used to read `minx maxx miny maxy minz maxz` -- all the x values, then all
the y values. That is the order the engine wants and the wrong order for a
person: nobody thinks of a room as two x values, they think of it as this corner
over to that corner. Read aloud, which is how a map is checked in a game with
nothing to look at, the corner form is the one you can follow.

Either corner may come first, which matters because that is how somebody marking
two corners walks them and how the builder records them. Requiring min before
max made every hand-written line a chance to silently invert a wall.

**A statement is one line and is never split across two.** The builder appends
to this file from inside the world, and it can only do that safely if every
line stands on its own.

## Doorways are made for you

Every `door` gets the strip of floor it stands in framed as a doorway, named
after the rooms on either side of it — "the doorway of your bedroom" where one
side is outside, "the doorway between your bedroom and the bathroom" where both
are rooms. Nobody writes those; `make_doorways()` asks the world what is on
each side once the whole file is in.

It matters because standing in a doorway the frame is half a metre away on both
sides, so "the nearest solid thing" is always the wall — and the one moment a
player most wants naming was the one moment the game named something else.

The `doorway` statement is only for overriding that: a porch that is not quite
either room, a gateway with a name of its own. It is deliberately not a zone,
because a doorway has to win the *name* without becoming the answer to what the
floor is made of.

**Let a zone reach over its own doorway.** The surface underfoot comes from the
zone, so a room whose zone stops at the wall leaves its threshold sounding like
whatever is under the map — a step of bare concrete in the middle of a house.

## The loader checks the map can be walked

Parsing is not the same as being walkable. Every zone is probed a stride apart
and every door is opened and measured; a room whose clear floor is narrower
than a stride, or a door whose gap is narrower than a body, is reported by name
alongside the parse errors.

Remember that a body has a radius of `PLAYER_RADIUS` (0.3 m), so a wall takes
0.3 m off the usable floor on each side and a door gap needs to be a good deal
wider than 0.6 m to be comfortable at a 0.75 m stride. A four metre room is
3.4 m of walkable floor. This check exists because that arithmetic is easy to
get wrong and impossible to hear: what the player gets is a wall the moment
they come through the door, with nothing anywhere saying why.

**Later statements win.** Two overlapping tiles at equal priority is a coin
toss, which made a patch of dirt laid over wide concrete read as concrete, so
each successive statement gets a higher priority. The file reads the way a map
is drawn: broad ground first, then what sits on top of it.

**Nothing here is trusted.** A malformed line is reported and skipped rather
than thrown, so one bad line costs that line and not the world.

## The builder writes these same lines

Ctrl+B in game sends one statement through this same parser and appends it to
this file — not around the parser, through it, so a built wall and a wall
written by hand cannot drift apart. Which statements it will accept is a list
on the server (`BUILDABLE` in `gs_builder.nvgt`), and the menu of them is sent
to the client, because the map format is the server's to know.

`name`, `surface`, `bounds` and `spawn` are deliberately not buildable: they
reconfigure the whole map and belong in the file, written by hand.

## A material is a sound, and now also a thickness

`wall`'s material names the `walls/<material>` sound a bump makes, and it also
decides how much that wall muffles what is behind it — heavy things stop more
than light ones (`wall_mass` in `world.nvgt`). A `door` unframes when it opens,
so an open doorway stops muffling with no extra statement.

## A platform is a floor, and a staircase is a platform that is not flat

    platform  0 0 20 20   6 6  wood  the upstairs landing
    platform  0 20 8 28   0 6  wood  the staircase

One statement covers both, because they are the same thing: a surface you can
be on top of. Give it the same z twice and it is a floor at that height -- an
upstairs, a landing, a table top. Give it two different z values and it is
climbable, and **page up and page down** walk you through that range.

A second statement for stairs would have been a second thing to keep in step
with the first, and the whole difference between them is one number.

Platforms are not solid. You walk onto one and stand on it; walking off the
edge of one is a fall, because that is what walking off a landing is -- the
fall damage already knows what to do about a three metre drop. A platform above
your head is a ceiling you walk under, not something you bump into.

What you are standing on is what your footsteps sound like, so a wooden
staircase inside a carpeted house is wood while you are on it and carpet again
at the bottom. A staircase announces itself when you are on one, because it is
somewhere to be and somewhere to find your way back to. A flat platform does
not: an upstairs floor and the room built on top of it are the same piece of
ground, and the room is the better name for it.

## A door is one declaration, and three things come out of it

    door 3 12 5 12  0 6  door1 the bedroom door

The tiles it blocks while shut, the tiles that open when it opens, and the tiles
that announce themselves as its doorway are **the same tiles**, read off the
same six numbers. Not kept in step with each other -- the same ones, so there is
no arithmetic that could come out differently for one of them.

A door three units wide is three units of solid, three units of opening and
three units of doorway, and there is no way to write a map in which that is not
true. Nobody writes a `doorway` line; one is generated from the door and named
after the rooms on either side. The `doorway` statement exists only to override
that -- a porch, a gateway with its own name.

The loader walks **every tile of every opening** at load and names any door
whose opening is partly blocked. The old check probed the door's centre, which
is exactly how a three-wide door with two blocked lanes passed it.

### Why a body has no width

It used to. A body was a circle of radius 0.3 m needing clearance on both sides,
and that one decision caused nearly every door bug in the game: a 1.5 m door
left 0.9 m a body could occupy, which at a 0.75 m stride was one lane. A
doorway then had to be inflated by half a stride to stop a stride straddling it,
which made the floor either side of every door announce itself as a threshold.

A body is one tile now. A tile is passable or it is not, the answer cannot vary
with where in the tile you are, and both problems stopped existing rather than
being fixed.
