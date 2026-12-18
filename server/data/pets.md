# Pet adoption

`pets.json` names adoptable dog NPC IDs and one home nook for the starting
house. `homeTrail`, if present, gives outdoor waypoints to help long walks
home. In a shared world adoption is exclusive: one owner per dog and one
dog per account. An owner has a separate stock of food and water at home.
Nursery NPCs and their original positions remain available until adoption.

Pet state lives in the existing encrypted account. The `.pet-owner` marker
has no pet or player data and makes it possible to restore already claimed
animals without scanning unrelated accounts. Do not remove it independently
of player data. A dog returns to the home nook while the owner is away and
pauses needs offline. Fetch keeps the football in exclusive custody until it
returns or the game recovers it on sign-in; it cannot be duplicated by pickup.
