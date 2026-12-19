# Eastgate activities

F12 opens the board. Stop at the stated start to begin, then follow the spoken directions and check in at the objectives. A route can ask for an item from your bag or offer a choice. The server saves each completed step with your account. Paid routes have cooldowns, and leaving voluntarily pays nothing.

The host can replace `activities.json` with a complete JSON array of up to 24 activities. A running server checks the file about every three seconds. It ignores invalid updates and can load the last valid backup beside the player records.

Each route has an `id`, `title`, `summary`, `pay` (0 to 50 coins), `cooldownSeconds` (0 to 7200; at least 45 if paid), `start` and up to 12 `steps`. A location has a `label`, integer `x`, `y`, `z`, and written `approach` directions. A step has an `id`, `at` location, `action`, and `result`. An optional `item` consumes one named bag item. Alternatively, `choices` contains two to five options, each with a `label`, `next` and `result`. `next` may point to a later step, `finish` or `leave`; leaving it blank advances to the next step or finishes after the last step. Cycles and unreachable location definitions are refused.

Changing or removing a route ends any active runs on that route, returns the player and items they already handed in, and pays half the old reward, rounded down. An offline player receives the same adjustment on sign-in. Unchanged routes keep their progress.

## In-game workshop

A Worldwright, Developer, Keystone or the selected solo Builder can open the workshop from Alt+D or F12. Start a new draft while standing at the start location, or open a published activity. Fill in its name, payout and cooldown, then add an objective at each stop. Existing objectives can keep their place or move to where you are standing. The workshop can add one-item handoffs or a two-option choice (continue or leave), and preserves existing branch destinations when editing labels. Use the host catalog for more complex routes.

Use Preview and publish to hear the plan before committing it. A change elsewhere in the catalog invalidates an old preview. Publishing saves one validated catalog and updates players without reconnecting. Drafts that are not published remain private to the editor's session.
