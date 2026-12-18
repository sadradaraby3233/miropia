# server/items

One JSON file per kind of thing. The filename is for humans; the `name` field
is what the game uses.

    {
      "name": "clay",
      "description": "Grey and dense, and it takes a thumbprint and keeps it.",
      "class": "material",
      "weight": 1.0,
      "flags": ["throwable"],
      "contains": []
    }

Where a thing does more than sit there:

    "opens_into": { "becomes": "opened_water_bottle",
                    "gives": { "stored_water": 50, "cap": 1 } }
    "holds":      { "stored_water": 50 }
    "drinks":     { "consumes": "stored_water", "amount": 1 }
    "cooks":      { "into": "fried_egg", "burns_into": "burnt_egg",
                    "cook_ticks": 300, "burn_ticks": 300 }
    "lights":     { "needs": "matchbox", "strikes_on": ["wood", "concrete"],
                    "consumed": true }
    "burns":      { "for": 180 }
    "size":       { "across": 1.7, "height": 1.0, "material": "metal" }
    "crushes":    { "into": "broken_match", "ticks": 45,
                    "sound": "walls/branch" }

| Field | Means |
|---|---|
| `name` | The lowercase id used by maps, recipes and saves |
| `display` | Optional spoken label. Keep punctuation simple: no commas or semicolons |
| `use.does` | `support_leg` or `support_skull` applies the matching fracture support. `restore_health` restores up to `use.amount` health points. Hold the item and use it |
| `description` | A sentence about the thing itself |
| `class` | What sort of thing it is. `container` implies containing; the rest is description |
| `weight` | Kilograms, and the two hands read it: past `CARRY_FREE_KG` in the hands, every step takes longer. The bag is exempt |
| `flags` | What it affords: `throwable`, `heavy`, `rideable`, `heatable`, `containing` |
| `contains` | For a container, the names of what it holds |
| `opens_into` | What it becomes when opened, and what that hands you |
| `holds` | How much of a counted resource carrying this lets you hold |
| `drinks` | What one mouthful costs |
| `cooks` | What it becomes over heat, and after how long |
| `lights` | That it starts a fire. `needs` is what the other hand must hold, `strikes_on` is ground rough enough to strike it on instead, `consumed` is whether it is used up. `"lights": {}` lights one on its own |
| `burns` | `for` is seconds of fuel. This is what makes something firewood |
| `size` | `across` is how far it reaches on the ground and `height` how tall it stands, both in metres; `material` names the `walls/` sound a bump into it plays. Optional: a file that says nothing gets something small and flat |
| `crushes` | What treading on it turns it into, how many ticks a foot has to stay on it, and what that sounds like. Optional |

## Weight is what the hands cost you

`weight` is kilograms and it is not decoration. What the two hands hold is
added up, and past `CARRY_FREE_KG` (3 kg) each step takes
`CARRY_TICKS_PER_KG` longer, capped so a load is never a full stop. The rule
lives in the server's movement rules (`OpenWorld.Server` `Movement`), because the client has to ask for steps at the
pace the server will grant them.

Set it so that the things carried in a hand *to use them* stay free -- a pot at
1.4, a pan at 1.2, a bottle at 0.55. What the allowance is there to bite on is
the things being *moved* rather than used: a crate at 4, a bicycle at 12.

**The bag is deliberately exempt.** It already holds a bicycle without comment,
and that abstraction is what makes one destination for everything the rule a
player can hold in their head. Hands are the half of carrying that is physical,
so hands are the half that weighs.

## Size decides whether a thing is walked into or walked over

There is no flag saying an item is solid, and there should not be one. The
question is "is it taller than a foot clears", and `height` answers it: at or
above `STEP_OVER_HEIGHT` (0.2 m) a thing is put into the coordinate map as a
solid and you walk into it, and below that you walk over it. Add a wheelie bin
and it will be solid because it is a metre tall, with no code change anywhere.

`across` is a diameter, and it is what a reach test measures against — you
reach for the near edge of a thing, so a bicycle is in reach from further off
than a match is.

Give a solid thing a `material` that exists under `client/sounds/walls/`, or
walking into it will fall back to the generic bump.

**Where a solid thing is placed matters.** Its footprint is somewhere nobody
can stand, so two solid things a metre apart in a map file leave a gap narrower
than a body between them.

## Crushing is a property of the thing

`crushes` is how a match becomes a broken match under a boot. `ticks` is how
long a foot has to stay on it, which is why walking straight over one is safe:
a stride takes the foot off well inside that, and the count starts again rather
than carrying on. Keep it short enough that it reads as "I stood on that" and
long enough that crossing a floor costs nothing.

Whatever it becomes needs a file of its own, or it will be picked up under its
raw id with no description.

## One name, and it is the id

There is no separate display name. A thing is called what it is called, and the
name is said with its underscores as spaces. A second, prettier name would be a
second place for two names to disagree.

## Descriptions are about the thing, not about the game

A description says what you would notice about the object — what it is made of,
what shape it is in, what it smells like. It never names a key, and it never
explains a mechanic. "The seal is broken and the cap is off", not "drink from it
with T": the keys change, and a bottle does not know what a key is.

**A file each, not one list.** Two authors adding two things touch two files
and never collide, and a file that will not parse is one broken thing rather
than a broken catalogue — the loader reports it by name and loads the rest.

## There used to be a second source

`data/items.txt` held the affordances while these files held the descriptions,
and for a while both were read. Two sources for one kind of thing is how a mug
ends up throwable in one file and not in the other, so that file is gone and
everything it held is a file in here.
