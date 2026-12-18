# server/players

One `.plinfo` file per player, named for the player: `kitsune.plinfo`,
`test.plinfo`. Each holds everything the game stores about that character —
health and stats, inventory, currency, rank, position, death count, everything.

**The files themselves are never committed.** They are live player data. Only
this README is tracked.

## The filename is attacker-controlled — sanitise it

A player name becomes a path here, which is the classic way this design gets
broken. Before a name ever touches the filesystem:

- **Allow only `[a-z0-9_-]`**, after lowercasing. Reject everything else
  rather than escaping it.
- **Reject Windows reserved names** — `con`, `prn`, `aux`, `nul`, `com1`..`com9`,
  `lpt1`..`lpt9`. `con.plinfo` cannot be created on Windows and the failure is
  obscure.
- **Reject `.` and `..` and anything containing a separator.** A name like
  `../../server` must never resolve.
- **Cap the length** so the full path stays well inside the OS limit.

Validation happens once, server-side, at account creation, and the sanitised
name is what is stored. Never sanitise at read time only.

## Lowercase on disk, always

Player names match case-insensitively
([aidocks/02](../../aidocks/02-input-and-menus.md#case-sensitivity)). Windows
filesystems are case-insensitive and Linux ones are not, so `Kitsune.plinfo`
and `kitsune.plinfo` are **one account on a Windows server and two on a Linux
server**. That is a silent duplicate-account bug that only appears after
deployment, and it is avoided by lowercasing the filename at the single point
where a name becomes a path.

## Encryption

These are encrypted per the project author's specification. Worth being clear
about what that does and does not buy: the key lives on the same machine as the
data, so this protects a leaked backup or a shared host, not a determined
server operator. It is not a substitute for the server-side validation in
[aidocks/05](../../aidocks/05-networking.md#6-authority-and-trust).

Two operational consequences: an encrypted file cannot be inspected or diffed
when debugging an account, so a read-only dump tool is worth having early; and
if the key is lost, every account is lost. Back the key up separately from the
data.
