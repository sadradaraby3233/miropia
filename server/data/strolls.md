# NPC strolls

`strolls.json` contains optional pairs of human NPC IDs. The leader walks
through the `stops` in order and repeats the route. The partner follows the
leader's trail. Both use real map collision and the same positional
footsteps as regular NPCs. For best results author a loop on walkable ground
that does not require opening a door or turning around in a one-tile lane.
Ordinary NPCs keep their usual schedules.

Each conversation is a list of turns with `speaker` 0 (leader) or 1 (partner)
and spoken `text`. Give people time to answer. Longer turns are divided into
short clauses, not spelled letter by letter. Line eligibility is determined
individually by a listener's range and walls. Conversational speech yields to
menus and direct game responses and does not queue when the reader is busy.
Screen reader speech itself is not stereo-panned. The speakers' footsteps
remain spatial, and speech cues report distance in words.

Any human NPC can optionally define `greet` and `bike_warning` under `says`.
Both have built-in fallbacks. Automatic greetings require proximity and the
player to face the NPC; they rearm once the player leaves the area.
