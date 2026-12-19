# server/recipes

One JSON file per recipe.

    { "recipe": "clay", "requires": { "mud": 1, "dirt": 1 }, "makes": 1 }

| Field | Means |
|---|---|
| `recipe` | The item name this makes |
| `requires` | What it takes, as item names and counts |
| `makes` | How many you get. Optional, one by default |

The player holds one thing in each hand and presses `T`. Requirements are
matched as a bag rather than in order, so mud left and dirt right is the same
recipe as the other way round — the alternative is authoring every recipe
twice.

## Exactly two things, because there are two hands

A recipe naming any other number of things is refused at load, by name, so it
is noticed rather than silently never matching.

That is not a limit waiting to be raised. Two hands is the constraint the whole
object system is built on ([aidocks/03](../../aidocks/03-world-model.md#8-objects-and-hands)),
and a recipe that wants three things is a recipe that wants a workbench — which
is a system nobody has asked for.

Anything more than one result goes to the bag, since a hand holds one thing.
