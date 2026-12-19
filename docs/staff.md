# Miropia NVGT staff roles

- Player: no staff tools.
- Wayfinder: can read the F11 Help Desk queues, claim a ticket, reply, close it, or reopen it.
- Worldwright: can do Help Desk work and open the Builder or structured editor from Alt+D. Ctrl+B also opens the Builder.
- Developer: can use Builder and manage Wayfinder and Worldwright ranks for other accounts. Cannot appoint, remove, or edit a Developer rank.
- Keystone: can also appoint or remove Developers. No one can assign or remove Keystone authority in game. Older saves marked `admin` are read as Keystone.

To configure a Keystone on a dedicated server, first have the trusted person create their account. Then add the existing account name to the host's `server/admins.txt` and restart. Each line holds one name, optionally followed by a `#` comment. Configured names cannot be registered, so do not list an unused name before creating the account. Source and compiled dedicated servers both start with no automatic staff grants.

In the solo game, the local client enables the Builder for the one account selected in its sign-in or registration screen. The grant is not saved and cannot manage ranks. It applies only to the loopback world hosted inside that client.

Open Alt+D and choose Staff roles to review signed-in accounts. The server checks all role changes again at the moment you make them. The legacy `/promote` and `/demote` commands can set Worldwright and Player respectively, subject to the same limits. You cannot change your own role in game.

## Live switches

Developer and Keystone see Gameplay systems and World keys in Alt+D. The menu lists features that this NVGT build can pause now. Changes apply after saving; a stale menu must be reopened. Players receive the disabled controls, and the server checks requests even from clients that do not follow the menu. Login, Escape, Alt+D and standing back up are not locked out. Disabling animals or adopted pets hides them from the world without deleting accounts or ownership.

`server/players/developer-policy.json` is part of the host's save data. The policy survives restart. Keep it with the player files and out of client packages.

## Builder previews

Choose a map addition from the Builder, mark the corners if needed, and fill in its details. The server reads back a preview. Choose Apply now to write the line or Discard to leave the map alone. Another builder's saved change, an outside file edit or someone moving into the footprint can make a preview stale. The server refuses these changes and preserves the prior map. Undo is limited to the last addition in this session and is available only to the builder who made it or an operator. It will not remove a platform someone is using.

## Structured live editor

Choose Live editor in Alt+D. Open an existing item, person or recipe by its item or content ID, or open the survival rates. The editor loads the current values and reads back the proposed change. Applying updates connected players and saves the change for the next world load. It refuses changes to keys, account files, paths and unsupported IDs. Recipe edits must still describe exactly two ingredient units, one per hand. The damage or collision settings of an item are not changed by renaming it or editing its description and weight.

## Authored files

Developer and Keystone can open Authored files from Alt+D. Read a numbered line by content ID, preview its replacement, then apply or discard. Item, dialogue, recipe, and survival files accept the fields supported by the structured editor; other fields stay untouched. A malformed file, stale preview or unsaved write is refused. An edited map is checked as a complete world, including a walkable spawn, and loads next time; use the Builder to add something to the currently running map. Creating a named map leaves the current world open and never replaces an existing map. Help Desk and other game systems have separate permissions and editors.

## F11 Help Desk

Players can file a ticket, read their private thread, reply, close it, or reopen it. Wayfinders and higher ranks can read the open queue and archive. An unclaimed ticket can be assigned to a staff member. Once claimed, only the reporter, assignee or an operator can change it. Other players cannot see the thread. Keep passwords and other secrets out of tickets.

Back up the host's `server/players/help-desk.dat` with the player data. The store is encrypted and authenticated with the server's data key, is independent of the map or asset pack, and is not included in a download. Without a data key the desk is unavailable. The host operation log records ticket numbers, actions and actor account names, not subjects or messages.

## Activity workshop

The Alt+D Activity workshop and F12 board share the same server-side catalog. Eligible builders can draft routes at their current location, add objectives, preview and publish to the running world. The server keeps unchanged routes in progress and compensates players on changed routes. See [activity authoring](../server/data/activities.md).
