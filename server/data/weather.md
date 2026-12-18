# Weather and seasons

`weather.json` is optional. It describes whole-world seasonal weather and
local positions that are roofed or collect puddles. Set `phaseTicks` to the
number of 60 Hz server ticks in one forecast period. Four periods make a
day for weather. The starting world uses 21,600 ticks per period, matching
six game hours, and three days per season. Each season repeats its named
pattern as needed. Supported kinds are `clear`, `drizzle`, `rain`, `wind`,
`flurries` and `snow`. F10 reports the current period and the next forecast.

Roof and low-spot boundaries are inclusive map coordinates. Roofs can
be `roof` or `metal`. They shelter the listener, keep floors dry, and
change which existing ambience recording plays. Low spots only flood on
near-ground outdoor tiles once enough rain has fallen. Native map water
always stays water. Snow accumulates gradually and melts when it warms.

The saved `weather-clock.dat` beside the player records is an elapsed-world
clock, not an account file. It updates periodically, when the phase changes,
and when the last player disconnects. The weather calendar advances while
the server runs. An unclean stop can lose up to one checkpoint interval.
