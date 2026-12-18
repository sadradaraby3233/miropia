# Authoring server activities

`activities.json` is a catalog of up to 24 server-side activities. A Worldwright
or Keystone can edit it from the in-game workshop, or the host can replace the
file atomically. Running servers check for changes every three seconds. Invalid
updates leave the preceding valid catalog in use, and a last-valid backup lives
beside the world's player records. Publish through the workshop for a preview.

Each activity has a stable `id`, `title`, `summary`, `pay` and `cooldownSeconds`.
A paid activity can award up to 50 coins and must wait at least 45 seconds before
another activity. `start` is a location with `label`, `x`, `y`, `z`, and spoken
`approach` instructions. A run can contain up to twelve `steps`. Each step has an
`id`, its `at` location, `action` and `result`. With no additional rule the
player must check in there. The optional `item` field requires and consumes one
ordinary item from the player's bag at the objective. Item and choice steps
are mutually exclusive.

Set `next` to the ID of a later objective, `finish` to finish with pay, or
`leave` to exit without pay. If omitted, it advances to the next objective or
finishes after the last. A `choices` array lists 2–5 options, each with its own
`label`, `next` and `result`. Paths only move forward; cycles and invalid
references are rejected. The workshop's two-choice template continues on the
first choice or exits without pay on the second. Define more complex forward
branches directly in the catalog.

Runs record their exact starting position and terms in the encrypted player
account. Replacing or removing an active route cancels that run, sends the
player back to where they started, returns contributed items and pays half
the interrupted payout (rounded down). The player can retry immediately.
If they were offline, the reset is applied on sign-in. Unchanged runs keep
their progress. New runs see the new catalog. The generic F12 client interprets no
activity logic, and a contents-only update does not reconnect players or require
a new executable. Changes to the engine or the protocol are separate releases.
