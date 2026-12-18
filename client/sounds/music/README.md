# client/sounds/music

Tracks. One file per track, named for what it is: `menu.ogg`, `town.ogg`,
`night.ogg`. The name without its extension is what a map asks for, prefixed
with this folder:

    music music/town -12
    music_zone 0 40 0 40 0 10 music/town -12

`music/menuloop` is the one name the game asks for by itself: if a file of that
name is here, it plays under the main menu, and if it is not, the menu is
silent. Nothing else is assumed — every other track is named by a map.

## This is not the ambience folder

An ambience is a sound in a place: it has a box, it is positioned, and from
outside the box you hear it from the nearest edge. Music has no place. It is
one unpositioned loop over the whole world, it does not turn when the player
turns, and exactly one track plays at a time.

## Variants do not apply here

Everywhere else in `sounds/`, trailing digits mean interchangeable takes —
`carpet1` through `carpet8` are one footstep. That is why a track should not
be called `theme1.ogg` and `theme2.ogg` unless you genuinely mean the game to
pick one of the two at random. Two different tunes get two different names.

## Length, loops and volume

Every track loops, so it wants to loop cleanly — a seam is far more obvious
with nothing to look at than it is in a game with a screen.

Leaving a music zone remembers where its track had got to, and walking back in
carries on from there rather than restarting. That only reads as intended on
something long enough to have a middle.

The player's music volume is a mixer, applied on top of whatever the map asks
for, so mix these at a normal level and let the map's decibel figure sit them
under the speech.
