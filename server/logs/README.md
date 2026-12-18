# server/logs

Server logs. **Not committed** — only this README is.

One file per day, `YYYY-MM-DD.log`, so old logs can be pruned by name without
parsing them.

Everything with authority gets logged: connections and disconnections, rank
changes (per
[aidocks/05](../../aidocks/05-networking.md#7-ranks-and-moderation), with caller,
target, action and tick), bans, and refused client intents — a client whose
moves are being rejected is either broken or cheating, and both are worth
seeing.

Log lines carry the tick as well as the wall-clock time. The tick is what
correlates a log line with the simulation; the timestamp is what correlates it
with a player saying "it happened around nine".
