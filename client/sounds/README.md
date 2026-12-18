# client/sounds

Sound assets, tracked in git. **These are source, not build output.**

Only the built pack (`*.opw`) is ignored. Rebuild it with `tools/build_pack.py`.

## Layout

    player/            what the body does: jump, fall, land, stand, hurt, bonebreak,
                       mend, blackout, bodymove, drag, dragstart, dragstop, eat, drink
    tiles/<surface>/   <n> steps, land, fall (the body settling: sitting), scuff, trip
    walls/<material>   what you hear when you bump into something. Every file is its
                       own material -- broken_glass2 is a different wall, not a variant
    doors/             dooropen<n>, doorclose<n>, door<n>, heavy, interior
    items/             get<n>, draw<n>, and get/<kind>, draw/<kind> per item kind
    vehicles/bike/     bikemove (the wheels turning, whatever the ground),
                       changetile (crossing onto other ground), pedal, brake,
                       coast, crash<n>, draw, stuck
    cooking/, fire/    fry, boil, smoke, fill; start, loop, low, settle, out, burn<n>
                       loop is the steady burning; burn<n> is fuel going on one
    ambiences/         zone atmospheres
    music/             tracks; not positioned, not variants -- see its README
    ui/                menu and interface feedback

Most of this came from a sound library the project author pointed at; see
`tools/import_sounds.py` for exactly what was taken and how it was renamed.
Re-run it against the same folder to refresh. Nothing here is generated.

## Naming

A variant is the base name followed by **digits and nothing else**. The
resolver matches `^<base>[0-9]*$`, never `<base>*`, because a prefix glob would
group `metal_box` with `metal` and `wooden_gate` with `wood`. See
[aidocks/01](../../aidocks/01-audio-output.md#match-on-digits-only--never-on-prefix).

Call sites use logical, extensionless names — `walls/metal`, not
`walls/metal3.ogg`. The resolver picks the variant and the format.

## Surfaces

45 surfaces, steps per surface discovered at load: bleacher (5), carpet (8), cement (5), chair (5), clay (5), cloth (5), concrete (5), deck (5), deepsand (5), diamond (5), dirt (5), fence (5), flint (5), glass (5), grass (5), gravel (5), hardwood (5), ice (5), large_rock (5), lawn (5), leaves (5), linoleum (5), marble (5), marsh (5), metal (5), mud (5), plank (5), plastic (5), puddle (5), rocks (5), sand (5), shallow (5), shortgrass (5), snow (5), soil (5), spring (5), stone (5), swamp (5), thickforrest (5), tree (5), unstableplank (5), water (5), weed (5), wetconcrete (5), wood (5).

Each surface has `land` and `fall`; most have `scuff` and `trip`, not yet used. `water` has no `fall`: the library's `waterfall` is a waterfall.

## Rules

- **Anything heard often needs at least four variants.** Footsteps, bumps,
  doors, impacts. A single file played thousands of times is the most audible
  cheapness in this medium — see
  [aidocks/01](../../aidocks/01-audio-output.md#repetition-is-a-defect).
- **Counts differ per surface and are discovered at load**, never hardcoded.
- **Never play the same variant twice in a row.**
- **Distinguishable, not merely different.** A menu click and a menu wrap must
  never be confusable, because that distinction is the only feedback the player
  gets.

## Size

697 files, about 78 MB, dominated by the ambience loops. Git handles this
fine now. If the ambience library keeps growing, Git LFS is the usual answer --
worth considering before it reaches a few hundred megabytes, not after.

See [aidocks/01-audio-output.md](../../aidocks/01-audio-output.md).
