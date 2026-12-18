# Work content

`work.json` is an ordered list of assignments. Stable `id` values are saved
in accounts. Keep the meaning and order of existing steps stable; add a new
ID for a replacement so an old job cannot resume on the wrong task.

Each order has a board (`courier`, `care` or `doctor`), name, summary, coin pay, minimum
experience count on that board, start, finish, and an ordered list of steps.
A location has a spoken label, whole game coordinates and approach directions.
A courier step carries one original dispatch parcel of `kg` weight until it
is handed over. A care step can identify a nearby NPC by `actor`, and can name
one real item kind as `supply` with its physical `pickup` location. The player
must pick up that item for the case, then use it at the step's destination.
Case supplies occupy the right hand but can't be sold or reused out of context.

The care board's `training: true` assignment can be completed once and is
required before other care shifts. Ordinary shifts and delivery runs are
repeatable and count toward their own experience thresholds. Legacy NPC
resource contracts still work separately.

Doctor cases require a signed-off university diploma. A doctor step may
provide `options`, a zero-based `correct` choice and `retry` text. A correct
decision advances to the next step; treating the patient can then require
physical pickup and application of a particular in-game supply. Keep this
as fictional game logic, not real-world clinical instructions.

Optional `induction-escort.json` identifies a stationary orderly, an
induction assignment and the corridor waypoints from reception to the
practice bay. The orderly opens doors on the route and waits for the
learner to catch up. The work journal provides independent directions when
the escort is busy, interrupted or not configured.
