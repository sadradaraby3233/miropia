# Staff and the in-game help desk

- **Wayfinder:** can see the F11 help desk inbox and claim, reply to, or close tickets.
- **Worldwright:** can also use the in-world Alt+D Builder.
- **Developer:** can also open system and key switches and the authored-file editor. Can do all ordinary staff work, including world editing. Only a Keystone can appoint or remove a Developer.
- **Keystone:** can also assign the first two ranks through the F11 help desk. Add existing trusted account names to the host's `server/admins.txt` (one per line) to bootstrap. Older saved `admin` accounts still have Keystone authority. Keystones cannot assign or remove Keystone authority in-game.

The in-process solo game offers the local player its builder without creating
a saved staff role. Connecting over the network does not grant builder access.
Players submit tickets in F11. Ticket messages are only visible to the reporter
and staff, and the server stores them in the encrypted `help-desk.dat` next to its
player accounts. Back up that file with the rest of the player data. It is not a
map or asset and must not be shipped in a client installer. Only ticket IDs,
action names and staff account names are written to the operation log, never the
ticket text. Ticket changes, replies and permissions are checked by the server.

## Edit while playing

Open Alt+D and choose the live editor. Type an existing content ID to see the
current item, NPC dialogue or recipe fields. You can also tune survival
rates and add one map line, including a live item placement. The editor
reads the proposed change before offering Apply now. The live world and
its saved content only change after Apply succeeds. Another editor's
commit or an external file edit can invalidate your preview.

Item edits preserve unrelated fields. NPC dialogue changes preserve the
NPC's position, schedule, trades and other lines. The map editor is additive: apply
a floor, sign, prop, door or wall without reloading players' state. Major map
restructure, global bounds and spawn changes still belong in offline map authoring.

## Publish an activity without restarting

Open the activity workshop from Alt+D or F12. Create a draft at your current
location, then move to each objective and add it. Set the text, optional
item to hand in, or two choices to continue or stop. You can also edit a
published activity's details and objectives. Preview the draft and choose
Publish to send it to the running server. New players use the new version
immediately. If their active activity changed, players return to their start,
are told to retry, get half the old payout, and recover any items they already
handed in. Unchanged activities are not reset.

A host can also edit the declarative catalog file. See
[activity authoring](../server/data/activities.md) for the full grammar.
New activity data and rules do not require a newer client once it has the
generic activity board. Adding new engine capabilities or wire formats still
requires deploying new binaries; the workshop does not execute arbitrary code.

## Live developer switches and authored files

Alt+D opens the developer form. Switch named gameplay systems and world
keys while players are connected. Pausing NPCs or animals removes them
from interaction and collision. Restarting a module makes its characters
visible again without resetting ownership. The policy survives server
restart. The developer chord, login and transport are intentionally not
switchable. The client suppresses disabled controls and the server refuses
the corresponding commands. Commands with more than one key remain
available through any enabled alias.

Developers can create separate maps and preview edits to selected lines
in authored item, NPC, recipe, gameplay JSON and map files. Rules, activity
catalogs and supported item, recipe and dialogue changes apply live. Broad
map replacements and other system definitions save for the next world
load; they do not move connected players unexpectedly. Use the regular
live editor to add a map feature immediately. The editor never opens
account, settings, credential or executable files.
