# server/npcs

One JSON file per person. The filename is their id unless the file says
otherwise, so renaming a person is renaming their file.

    {
      "id": "mara",
      "name": "Mara",
      "at":    { "x": 12, "y": 12 },
      "goes":  [ { "hour": 7, "x": 12, "y": 12 },
                 { "hour": 9, "x": 3,  "y": 9  } ],
      "says":  { "default": "Morning. Cold out, is it not.",
                 "work": "I dig on the east side most days." },
      "sells": { "bread": 6 },
      "buys":  { "dirt": 2 },
      "job":   { "resource": "dirt", "count": 5, "pay": 20,
                 "pitch": "I need earth for the beds." }
    }

| Field | Means |
|---|---|
| `id` | What the game calls them. Lowercase. Defaults to the filename |
| `name` | What is said about them, and what a player hears |
| `at` | Where they are before the day's route takes over |
| `goes` | A route: from `hour`, they are at `x`, `y`. Sorted by hour at load |
| `says` | Topic to line. `default` is what they say when nothing else fits, and `gift` is what they say when handed something |
| `sells` | Item to price, in coins |
| `buys` | Item to price, in coins |
| `job` | Work they will offer: what to fetch, how many, what it pays, and how they ask |

## What they will swap, and what they will not

Bartering reads `buys` and `sells` rather than a table of its own. Offer them
something they buy and they value it at that price, then hand back the most
valuable thing they *sell* that the price covers. Offer something they do not
buy and they say they do not need it. So a shopkeeper who buys stone at 4 and
sells bread at 6 will not trade bread for one stone — and that is the file
saying so, not a rule in the code.

Everything but `id` and `name` is optional. Somebody with no `goes` stands
where `at` put them; somebody with no `sells` or `buys` does not trade.

## A file each, not one list

They used to live in one `data/npcs.txt` in a verb-first syntax of their own —
a second parser to maintain, a second syntax to remember, and one file two
authors could not add two people to without colliding. The items settled this
first: a file each, so a person who will not parse is one broken person
reported by name while the rest of the town still turns up.

## More than one behaviour, or they are not a character

`aidocks/04` quotes the community thread on this: *"the simplistic enemies that
chase you and play one sound and hit you when they're near your tile and…
that's it."* The smallest thing worth shipping is a daily route — somewhere to
be in the morning and somewhere else in the evening — because being somewhere
is what makes finding them worth doing.

Three people with real routines beat thirty standing still.
