using OpenWorld.Physics;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.World;
using System.Text.Json;
using System.Globalization;
using OpenWorld.Shared;

namespace OpenWorld.Server;

/// <summary>
/// Game systems (Phase 6 parity sweep): two hands and what they weigh,
/// crafting from the recipe files, cooking over heat, fires, survival,
/// riding, and the spire sense. These are genuinely simplified next to
/// the old mixins — containers are bag-counted rather than object
/// graphs, a held vessel cooks the first cookable thing you carry —
/// and each simplification is stated where it lives, not hidden.
/// </summary>
public sealed partial class GameServer
{
    private sealed class Fire
    {
        public ulong Id;
        public int X, Y, Z;
        public long FuelTicks;
        public long MaxFuel;
        public bool Low => FuelTicks < MaxFuel * 0.2;
    }

    private readonly List<Fire> _fires = new();
    private ulong _nextFireId;
    private const string CraftingBookKind = "crafting_book";
    private readonly Dictionary<string, (string Category, string[] Steps)> _recipeGuide = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, (Dictionary<string, int> Requires, int Makes)> _recipes =
        new(StringComparer.OrdinalIgnoreCase);

    public int LoadRecipes(string dir)
    {
        int loaded = 0;
        if (!Directory.Exists(dir)) { Log.Add("recipes directory not found: " + dir); return 0; }
        foreach (string file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        { int before = _recipes.Count; LoadRecipeFile(file); if (_recipes.Count > before || _recipes.Keys.Any(k => k == Path.GetFileNameWithoutExtension(file))) loaded++; }
        return loaded;
    }

    public IReadOnlyList<string> RecipeNames => _recipes.Keys.ToList();

    // ---------- weight ----------

    public double CarriedKg(ConnectedPlayer p)
    {
        double kg = ParcelKg(p) + (HeldWorkSupply(p)?.Weight ?? 0);
        foreach (string name in p.Carrying.Names)
            kg += (Items.KindOf(name)?.Weight ?? 0) * p.Carrying.CountOf(name);
        if (p.LeftHand.Length > 0) kg += Items.KindOf(p.LeftHand)?.Weight ?? 0;
        if (p.RightHand.Length > 0) kg += Items.KindOf(p.RightHand)?.Weight ?? 0;
        return kg;
    }

    /// <summary>Base cadence plus the carrying rule: free up to 3 kg,
    /// then +2 ticks per kilo, capped at +30. Riding halves it.</summary>
    public long StepCadenceFor(ConnectedPlayer p, bool running)
    {
        long cadence = Movement.StepCadenceTicks(running);
        double over = CarriedKg(p) - 3.0;
        if (over > 0) cadence += Math.Min(30, (long)(over * 2));
        if (p.RidingKind.Length > 0) cadence = Math.Max(Movement.TapMinTicks, cadence / 2);
        return cadence;
    }

    public string SerialiseBag(ConnectedPlayer p) => string.Join(";",
        p.Carrying.Names.Select(n => $"{n},{p.Carrying.CountOf(n)},{(Items.KindOf(n)?.Weight ?? 0):0.##},{Items.DisplayOf(n)}"));

    private void Notice(ConnectedPlayer p, string text) =>
        Send(p.PeerId, Packet(Protocol.Notice, ("text", text)), Protocol.ChannelEvent);

    private void NoticeWithSound(ConnectedPlayer p, string text, string sound) =>
        Send(p.PeerId, Packet(Protocol.Notice, ("text", text), ("sound", sound), ("important", true)), Protocol.ChannelEvent);

    private void SendHands(ConnectedPlayer p, string message = "")
    {
        Send(p.PeerId, Packet(Protocol.Hands,
            ("left", p.LeftHand), ("right", p.RightHand),
            ("left_name", p.LeftHand.Length > 0 ? Items.DisplayOf(p.LeftHand) : ""),
            ("right_name", HeldWorkSupply(p)?.DisplayName ?? (p.RightHand.Length > 0 ? Items.DisplayOf(p.RightHand) : "")),
            ("hands_kg", CarriedKg(p)), ("text", message)), Protocol.ChannelEvent);
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
    }

    // ---------- hands ----------

    private void DoTakeOut(ConnectedPlayer p, JsonElement root)
    {
        string item = Str(root, "item").ToLowerInvariant();
        string handName = Str(root, "hand");
        int hand = handName == "left" ? 0 : handName == "right" ? 1 : (p.LeftHand.Length == 0 ? 0 : 1);
        if ((hand == 0 ? p.LeftHand : p.RightHand).Length > 0)
        { Notice(p, $"Your {(hand == 0 ? "left" : "right")} hand is already holding something."); return; }
        if (!p.Carrying.Take(item)) { Notice(p, "You are not carrying that."); return; }
        if (hand == 0) p.LeftHand = item; else p.RightHand = item;
        if (Items.KindOf(item) is { } takenKind && takenKind.Has("containing")) EnsureContainer(p, hand, item);
        p.NeedsSave = true;
        SendHands(p, $"You take out {Items.DisplayOf(item)} into your {(hand == 0 ? "left" : "right")} hand.");
        HeardAt("items/draw/" + item, p.X, p.Y, p.Z);
    }

    private void DoHand(ConnectedPlayer p, JsonElement root)
    {
        string handName = Str(root, "hand");
        if (handName.Length == 0) { SendHands(p); return; }
        int hand = handName == "left" ? 0 : 1;
        string heldItem = hand == 0 ? p.LeftHand : p.RightHand;
        if (heldItem.Length == 0) { Notice(p, $"Your {(hand == 0 ? "left" : "right")} hand is empty."); return; }
        if (ContainerOf(p, hand) is { Contents.Total: > 0 })
        { Notice(p, "Empty it first — what is inside would be lost."); return; }
        _containers.Remove((p.PeerId, hand));
        if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
        p.Carrying.Add(heldItem);
        p.CookTicksHeld[hand] = 0;
        p.NeedsSave = true;
        SendHands(p, $"You put away {Items.DisplayOf(heldItem)}.");
    }

    private void DoThrow(ConnectedPlayer p, JsonElement root) => DoThrowHand(p, Str(root, "hand") == "right" ? 1 : 0);

    private void DoThrowHand(ConnectedPlayer p, int hand)
    {
        string heldItem = hand == 0 ? p.LeftHand : p.RightHand;
        if (heldItem.Length == 0) { Notice(p, "That hand is empty."); return; }
        if (ContainerOf(p, hand) is { Contents.Total: > 0 })
        { Notice(p, "Not with things inside it."); return; }
        _containers.Remove((p.PeerId, hand));
        if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
        ThrowBallistics(p, heldItem);
    }

    /// <summary>A throw is ballistics now, not a fixed tile count: the arm
    /// gives one effort, so mass decides the launch speed, and the arc,
    /// bounces and roll are Jolt's answer against the live collider world.
    /// The item still comes to rest on a whole tile, because the world
    /// speaks tiles; how it got there is continuous.</summary>
    private void ThrowBallistics(ConnectedPlayer p, string heldItem)
    {
        ItemKind? kind = Items.KindOf(heldItem);
        double kg = Math.Max(0.05, kind?.Weight ?? 0.5);
        int heading = Movement.HeadingFrom(p.Facing, 1, 0);
        double rad = Movement.Norm(heading) * Math.PI / 180.0;
        double speed = Math.Clamp(9.0 / Math.Sqrt(kg), 2.0, 14.0); // one arm effort
        if (p.ArmFractured) speed *= 0.62;
        double radius = kind is null || kind.SizeAcross <= 0 ? 0.15 : Math.Clamp(kind.SizeAcross / 2.0, 0.05, 0.40);
        double restitution = kind?.Has("bouncy") == true ? 0.65 : 0.25;

        EnsurePhysicsWorld();
        AddPersonColliders(p);
        ThrowOutcome outcome;
        try
        {
            outcome = Physics.Throw(p.X, p.Y, p.Z,
                Math.Sin(rad) * speed, 3.5, Math.Cos(rad) * speed, kg, radius, restitution);
        }
        finally { Physics.ClearPersons(); }

        int tx = outcome.X, ty = outcome.Y, tz = outcome.Z;
        // A rounded rest position can straddle a tile edge: never leave the
        // item inside a solid its own body did not fit into.
        int guard = 0;
        while (guard++ < 24 && World.SolidAt(tx, ty, tz) is not null)
        {
            tx -= Movement.HeadingDx(heading); ty -= Movement.HeadingDy(heading);
            if (!World.InsideBounds(tx, ty, tz)) { tx = p.X; ty = p.Y; tz = p.Z; break; }
        }

        int sounded = 0;
        foreach (Impact impact in outcome.Impacts)
        {
            if (impact.Speed < 2.0 || sounded >= 4) continue;
            sounded++;
            int ix = (int)Math.Round(impact.X), iy = (int)Math.Round(impact.Y), iz = (int)Math.Round(impact.Z);
            // Heard when it would happen: bounces come closer and quieter.
            QueueHeardAt(impact.Material.Length > 0 && impact.Material != "person" ? "walls/" + impact.Material : "items/drop/" + heldItem, ix, iy, iz, impact.TimeSeconds);
        }
        if (outcome.Impacts.FirstOrDefault(i => i.Material == "person" && i.Speed >= 1.5) is { Name.Length: >0 } hit)
        {
            Notice(p, $"It hits {hit.Name}.");
            if (string.IsNullOrEmpty(hit.NpcId) && _peers.Values.FirstOrDefault(q => q.Playing && q.Name == hit.Name) is { } struck)
                Notice(struck, $"{Items.DisplayOf(heldItem)} hits you!");
        }
        CheckThrownNpcInjuries(p, outcome, kg);
        Items.Place(heldItem, tx, ty, tz);
        p.NeedsSave = true;
        QueueHeardAt("items/drop/" + heldItem, tx, ty, tz, outcome.FlightSeconds);
        SendHands(p, $"You throw {Items.DisplayOf(heldItem)}.");
    }

    // ---------- the ball ----------

    /// <summary>Space with a ball: held, it is thrown with the usual
    /// ballistics; loose on the ground within foot reach and in the front
    /// half, it is kicked forward — low, fast and bouncy. Returns true
    /// when a ball was involved, so other uses keep their turn.</summary>
    internal bool TryBallUse(ConnectedPlayer p)
    {
        for (int hand = 0; hand < 2; hand++)
        {
            string heldItem = hand == 0 ? p.LeftHand : p.RightHand;
            if (heldItem.Length == 0) continue;
            if (Items.KindOf(heldItem)?.Has("bouncy") != true) continue;
            DoThrowHand(p, hand);
            return true;
        }
        // The nearest BOUNCY thing in foot reach — not simply the nearest
        // thing, or the bike at your feet would swallow the kick.
        LooseItem? ball = Items.Loose
            .Where(i => i.Z == p.Z && Items.KindOf(i.ItemKind)?.Has("bouncy") == true &&
                        Math.Abs(i.X - p.X) <= 1 && Math.Abs(i.Y - p.Y) <= 1)
            .OrderBy(i => (i.X - p.X) * (i.X - p.X) + (i.Y - p.Y) * (i.Y - p.Y))
            .FirstOrDefault();
        if (ball is null) return false;
        double rad = Movement.Norm(p.Facing) * Math.PI / 180.0;
        double fx = Math.Sin(rad), fy = Math.Cos(rad);
        double dx = ball.X - p.X, dy = ball.Y - p.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > 0.01 && (dx * fx + dy * fy) / dist <= 0.5) return false; // not in front of you
        KickBall(p, ball, fx, fy);
        return true;
    }

    /// <summary>A kick is a low, hard launch: the same ballistics as a
    /// throw, driven mostly along the ground so the ball bounces and
    /// rolls out ahead. The resting tile is physical, never a table.</summary>
    private void KickBall(ConnectedPlayer p, LooseItem ball, double fx, double fy)
    {
        ItemKind? kind = Items.KindOf(ball.ItemKind);
        double kg = Math.Max(0.05, kind?.Weight ?? 0.15);
        double radius = kind is null || kind.SizeAcross <= 0 ? 0.11 : Math.Clamp(kind.SizeAcross / 2.0, 0.05, 0.40);
        const double speed = 8.0, up = 1.2;
        // The boot meets the ball now; the existing sound also marks the later bounces.
        HeardAt("items/drop/ball", ball.X, ball.Y, ball.Z);
        EnsurePhysicsWorld();
        Items.Remove(ball);
        AddPersonColliders(p);
        ThrowOutcome outcome;
        try
        {
            outcome = Physics.Throw(ball.X, ball.Y, ball.Z, fx * speed, up, fy * speed, kg, radius,
                restitution: 0.65, friction: 0.6, launchHeightM: 0.3);
        }
        finally { Physics.ClearPersons(); }
        int tx = outcome.X, ty = outcome.Y, tz = outcome.Z;
        int guard = 0;
        while (guard++ < 24 && World.SolidAt(tx, ty, tz) is not null)
        {
            tx -= (int)Math.Round(fx); ty -= (int)Math.Round(fy);
            if (!World.InsideBounds(tx, ty, tz)) { tx = ball.X; ty = ball.Y; tz = ball.Z; break; }
        }
        int sounded = 0;
        foreach (Impact impact in outcome.Impacts)
        {
            if (impact.Speed < 1.5 || sounded >= 5 || impact.TimeSeconds < 0.08) continue;
            sounded++;
            QueueHeardAt(impact.Material.Length > 0 && impact.Material != "person" ? "walls/" + impact.Material : "items/drop/" + ball.ItemKind,
                (int)Math.Round(impact.X), (int)Math.Round(impact.Y), (int)Math.Round(impact.Z), impact.TimeSeconds);
        }
        if (outcome.Impacts.FirstOrDefault(i => i.Material == "person" && i.Speed >= 1.5) is { Name.Length: >0 } hit)
        {
            Notice(p, $"It hits {hit.Name}.");
            if (string.IsNullOrEmpty(hit.NpcId) && _peers.Values.FirstOrDefault(q => q.Playing && q.Name == hit.Name) is { } struck)
                Notice(struck, $"{Items.DisplayOf(ball.ItemKind)} hits you!");
        }
        CheckThrownNpcInjuries(p, outcome, kg);
        Items.Place(ball.ItemKind, tx, ty, tz);
        QueueHeardAt("items/drop/" + ball.ItemKind, tx, ty, tz, outcome.FlightSeconds);
        Notice(p, $"You kick {Items.DisplayOf(ball.ItemKind)}.");
    }

    // ---------- crafting ----------

    private bool CanMake(string recipe, ConnectedPlayer p, out (Dictionary<string, int> Requires, int Makes) found)
    {
        found = default;
        if (!_recipes.TryGetValue(recipe, out found)) return false;
        return found.Requires.All(kv => p.Carrying.CountOf(kv.Key) >= kv.Value);
    }

    private void DoCraft(ConnectedPlayer p, JsonElement root)
    {
        string recipe = root.ValueKind == JsonValueKind.Object ? Str(root, "recipe").ToLowerInvariant() : "";
        if (recipe.Length == 0)
        {
            var makeable = _recipes.Keys.Where(r => CanMake(r, p, out _)).ToList();
            string list = string.Join(";", makeable);
            if (root.ValueKind == JsonValueKind.Object && Bool(root, "book"))
            {
                if (HasOpenCraftingBook(p)) OpenCraftingBook(p);
                else Notice(p, "Find the crafting book in the house and open it to read recipes.");
            }
            else Send(p.PeerId, Packet(Protocol.Craftable, ("list", list)), Protocol.ChannelEvent);
            return;
        }
        if (!CanMake(recipe, p, out var found)) { Notice(p, "You do not have what that takes."); return; }
        foreach (var kv in found.Requires) p.Carrying.Take(kv.Key, kv.Value);
        // The result goes into a free hand if there is one — after making
        // something you are holding the thing you made.
        if (p.LeftHand.Length == 0) p.LeftHand = recipe;
        else if (p.RightHand.Length == 0) p.RightHand = recipe;
        else p.Carrying.Add(recipe);
        if (found.Makes > 1) p.Carrying.Add(recipe, found.Makes - 1);
        p.NeedsSave = true;
        Log.Add($"CRAFT {p.Name} made {recipe} x{found.Makes}");
        SendHands(p, $"You make {Items.DisplayOf(recipe)}.");
        HeardAt("ui/notify", p.X, p.Y, p.Z);
    }

    private bool HoldsOpenCraftingBook(ConnectedPlayer p) =>
        (p.LeftHand == CraftingBookKind && p.RightHand.Length == 0) ||
        (p.RightHand == CraftingBookKind && p.LeftHand.Length == 0);

    private bool GroundCraftingBookWithinReach(ConnectedPlayer p)
    {
        if (p.Airborne) return false;
        if (Items.HasAtTile(CraftingBookKind, p.X, p.Y, p.Z)) return true;
        int nx = p.X + Movement.HeadingDx(p.Facing), ny = p.Y + Movement.HeadingDy(p.Facing);
        return World.SolidAt(nx, ny, p.Z) is null && Items.HasAtTile(CraftingBookKind, nx, ny, p.Z);
    }

    private bool HasOpenCraftingBook(ConnectedPlayer p) => HoldsOpenCraftingBook(p) || GroundCraftingBookWithinReach(p);

    private void OpenCraftingBook(ConnectedPlayer p)
    {
        var entries = _recipes.OrderBy(pair => RecipeLabel(pair.Key), StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair =>
            {
                var meta = _recipeGuide.GetValueOrDefault(pair.Key, (Category: "Other", Steps: Array.Empty<string>()));
                var guide = DescribeRecipeGuide(pair.Key);
                return new RecipeEntry(pair.Key, RecipeLabel(pair.Key), pair.Value.Makes,
                    pair.Value.Requires.Select(need => new RecipeNeed(RecipeLabel(need.Key), need.Value, p.Carrying.CountOf(need.Key))).ToArray(),
                    meta.Category, guide.Steps, guide.Resources);
            }).ToArray();
        Send(p.PeerId, Packet(Protocol.RecipeRead, ("book", JsonSerializer.SerializeToElement(entries))), Protocol.ChannelEvent);
    }

    private (string Resources, string[] Steps) DescribeRecipeGuide(string item)
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var stock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var steps = new List<string>();
        bool Plan(string id, int needed, int depth)
        {
            if (depth > 8 || needed is < 1 or > 1000 || steps.Count > 40) return false;
            int fromStock = Math.Min(needed, stock.GetValueOrDefault(id));
            stock[id] = stock.GetValueOrDefault(id) - fromStock;
            needed -= fromStock;
            if (needed == 0) return true;
            if (!_recipes.TryGetValue(id, out var recipe))
            {
                resources[id] = resources.GetValueOrDefault(id) + needed;
                return true;
            }
            if (recipe.Makes < 1 || !active.Add(id)) return false;
            int batches = (needed + recipe.Makes - 1) / recipe.Makes;
            foreach (var need in recipe.Requires)
                if (need.Value is < 1 or > 1000 || !Plan(need.Key, batches * need.Value, depth + 1)) return false;
            if (_recipeGuide.TryGetValue(id, out var meta) && meta.Steps.Length > 0)
            {
                if (batches > 1) steps.Add($"Repeat this sequence {batches} times for {RecipeLabel(id)}.");
                steps.AddRange(meta.Steps);
            }
            else if (recipe.Requires.Values.Sum() == 2)
            {
                string[] pair = recipe.Requires.SelectMany(need => Enumerable.Repeat(RecipeLabel(need.Key), need.Value)).ToArray();
                string output = $"{recipe.Makes} {RecipeLabel(id)}";
                steps.Add($"Hold {pair[0]} in one hand and {pair[1]} in the other. Press T to make {output}." +
                    (batches > 1 ? $" Repeat with fresh materials until you have done this {batches} times." : ""));
            }
            else steps.Add($"No hand assembly steps are recorded for {RecipeLabel(id)}.");
            stock[id] += batches * recipe.Makes - needed;
            active.Remove(id);
            return true;
        }
        if (!Plan(item, _recipes[item].Makes, 0)) return ("", ["No complete assembly sequence is recorded for this recipe."]);
        return (string.Join(", ", resources.Select(kv => $"{kv.Value} {RecipeLabel(kv.Key)}")), steps.ToArray());
    }

    private string RecipeLabel(string id) => Items.DisplayOf(id).Replace('_', ' ');

    // ---------- cooking ----------

    /// <summary>At a heat source, a heatable container in hand cooks
    /// what is INSIDE it — the pan is an object, not a view of the bag.
    /// Heat progress lives on the container, so lifting it off pauses
    /// and coming back resumes. Raw becomes cooked; cooked left too
    /// long burns, with a warning first so burning is avoidable.</summary>
    private void StepCooking()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing) continue;
            if (World.HeatAt(p.X, p.Y, p.Z).Length == 0 && NearbyFire(p) is null) continue;
            for (int hand = 0; hand < 2; hand++)
            {
                string vessel = hand == 0 ? p.LeftHand : p.RightHand;
                if (vessel.Length == 0) continue;
                ItemKind? kind = Items.KindOf(vessel);
                if (kind is null || !kind.Has("heatable") || !kind.Has("containing")) continue;
                ContainerState box = EnsureContainer(p, hand, vessel);
                string? raw = box.Contents.Names.FirstOrDefault(n => Items.KindOf(n) is { CookInto.Length: > 0 });
                if (raw is not null)
                {
                    ItemKind item = Items.KindOf(raw)!;
                    if (box.HeatTicks == 0) Notice(p, $"{Items.DisplayOf(raw)} starts to cook.");
                    box.HeatTicks++;
                    if (box.HeatTicks < item.CookTicks) continue;
                    box.HeatTicks = 0;
                    box.Contents.Take(raw);
                    box.Contents.Add(item.CookInto);
                    p.NeedsSave = true;
                    Notice(p, $"{Items.DisplayOf(item.CookInto)} is done. Take it out before it burns.");
                    HeardAt(item.CookInto == "boiled_water" ? "cooking/boil" : "cooking/fry", p.X, p.Y, p.Z);
                    continue;
                }
                string? cooked = box.Contents.Names.FirstOrDefault(n => Items.RecipeForCooked(n) is not null);
                if (cooked is null) continue;
                ItemKind recipeKind = Items.RecipeForCooked(cooked)!;
                if (box.BurnTicks == 0) Notice(p, $"{Items.DisplayOf(cooked)} is starting to catch. Take it off the heat.");
                box.BurnTicks++;
                if (box.BurnTicks < recipeKind.BurnTicks) continue;
                box.BurnTicks = 0;
                box.Contents.Take(cooked);
                box.Contents.Add(recipeKind.BurnInto);
                p.NeedsSave = true;
                Notice(p, $"{Items.DisplayOf(cooked)} has burnt.");
            }
        }
    }

    // ---------- fire ----------

    private void StepFires()
    {
        bool changed = false;
        for (int i = _fires.Count - 1; i >= 0; i--)
        {
            Fire fire = _fires[i];
            bool wasLow = fire.Low;
            fire.FuelTicks--;
            if (fire.FuelTicks <= 0)
            {
                HeardAt("fire/out", fire.X, fire.Y, fire.Z);
                _fires.RemoveAt(i);
                changed = true;
            }
            else changed |= wasLow != fire.Low;
        }
        // Refresh per-listener distance and blockage without resending an
        // unchanged snapshot on every move or using one wall value for all.
        if (changed || (_fires.Count > 0 && _tick % 30 == 0)) SendFires();
    }

    private void SendFires()
    {
        foreach (ConnectedPlayer player in _peers.Values)
            if (player.Playing) SendFires(player);
    }

    private void SendFires(ConnectedPlayer player)
    {
        string packed = string.Join(";", _fires
            .Where(f => player.Within(f.X, f.Y, (int)HearingRangeUnits))
            .Select(f => $"{f.Id},{f.X},{f.Y},{f.Z},{(f.Low ? "low" : "burn")}," +
                World.BlockageBetween(player.X, player.Y, player.Z, f.X, f.Y, f.Z).ToString("0.##", CultureInfo.InvariantCulture)));
        if (!FeatureOn("fire") || packed == player.LastFireSnapshot) return;
        player.LastFireSnapshot = packed;
        Send(player.PeerId, Packet(Protocol.Fires, ("list", packed)), Protocol.ChannelEvent);
    }

    private Fire? NearbyFire(ConnectedPlayer p) => _fires.FirstOrDefault(f =>
        f.Z == p.Z && Math.Abs(f.X - p.X) <= 1 && Math.Abs(f.Y - p.Y) <= 1);

    /// <summary>Lighting and feeding fires rides on `use`, tried after
    /// signs and doors: hold something that lights, stand somewhere
    /// burnable. Returns true if it handled the key.</summary>
    internal bool TryFireUse(ConnectedPlayer p)
    {
        Fire? near = NearbyFire(p);
        string lighter = p.LeftHand.Length > 0 && Items.KindOf(p.LeftHand) is { Lights: true } ? p.LeftHand
                       : p.RightHand.Length > 0 && Items.KindOf(p.RightHand) is { Lights: true } ? p.RightHand : "";
        if (near is not null)
        {
            int leftSeconds = Items.KindOf(p.LeftHand)?.FuelSeconds ?? 0;
            int rightSeconds = Items.KindOf(p.RightHand)?.FuelSeconds ?? 0;
            if (leftSeconds == 0 && rightSeconds == 0)
            {
                Notice(p, "The fire crackles. Bring something burnable to feed it.");
                return true;
            }
            int hand = leftSeconds > 0 ? 0 : 1;
            if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
            _containers.Remove((p.PeerId, hand));
            near.FuelTicks += (long)(hand == 0 ? leftSeconds : rightSeconds) * 60;
            near.MaxFuel = Math.Max(near.MaxFuel, near.FuelTicks);
            p.NeedsSave = true;
            SendFires();
            SendHands(p, "You feed the fire.");
            return true;
        }
        if (lighter.Length == 0) return false;
        int seconds = (int)World.FireSecondsFrom(World.SurfaceAt(p.X, p.Y, p.Z));
        if (seconds <= 0) { Notice(p, "Nothing here will burn."); return true; }
        _fires.Add(new Fire { Id = ++_nextFireId, X = p.X, Y = p.Y, Z = p.Z, FuelTicks = seconds * 60L, MaxFuel = seconds * 60L });
        SendFires();
        HeardAt("fire/start", p.X, p.Y, p.Z);
        Notice(p, "You light a fire.");
        return true;
    }

    // ---------- survival ----------

    internal static string SurvivalText(string kind, double value)
    {
        string label = kind == "thirst" ? "thirsty" : "hungry";
        string extra = value > 900 ? $" You are dying of {label[..^1]}." : value > 750 ? $" You are very {label}." : value > 500 ? $" You are getting {label}." : "";
        string noun = kind == "thirst" ? "Thirst" : "Hunger";
        return $"{noun}: {(int)value} of 1000.{extra}";
    }

    private void StepSurvival()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing) continue;
            p.Thirst += ThirstPerMinute / 3600.0;
            p.Hunger += HungerPerMinute / 3600.0;
            p.Dirtiness = Math.Min(100, p.Dirtiness + 1.0 / 3600.0);
            if (!World.IsWater(WeatherSurface(p.X, p.Y, p.Z)))
                p.Wetness = Math.Max(0, p.Wetness - 2.0 / 3600.0);
            if (World.ShowerAt(p.X, p.Y, p.Z).Length > 0) { p.Dirtiness = 0; p.Wetness = 100; }
            if (p.Thirst >= 1000 || p.Hunger >= 1000)
            {
                string cause = p.Thirst >= 1000 ? "thirst" : "hunger";
                p.Thirst = Math.Min(p.Thirst, 500); p.Hunger = Math.Min(p.Hunger, 500);
                TeleportPlayer(p, _spawnX, _spawnY, _spawnZ);
                p.NeedsSave = true;
                // One of the few notices important enough to carry a
                // sound: passing out is not routine information.
                Send(p.PeerId, Packet(Protocol.Notice, ("text", $"You black out from {cause} and wake up at home."),
                    ("sound", "player/blackout"), ("important", true)), Protocol.ChannelEvent);
                SendState(p);
            }
        }
    }

    // The approved whistle still works as a positional cue. A nearby dog
    // that can reach the caller may also respond.
    private bool TryWhistle(ConnectedPlayer p)
    {
        if (Items.KindOf(p.LeftHand)?.UseDoes != "whistle" && Items.KindOf(p.RightHand)?.UseDoes != "whistle") return false;
        if (_tick - p.LastWhistleTick >= 42)
        {
            p.LastWhistleTick = _tick;
            HeardAt("items/use/whistle", p.X, p.Y, p.Z);
            CallNearbyDog(p);
        }
        return true;
    }

    /// <summary>Eating and drinking from a hand, tried by `use` after
    /// fires. Restores what the item file says it restores.</summary>
    internal bool TryEatDrink(ConnectedPlayer p)
    {
        for (int hand = 0; hand < 2; hand++)
        {
            string heldItem = hand == 0 ? p.LeftHand : p.RightHand;
            if (heldItem.Length == 0) continue;
            ItemKind? kind = Items.KindOf(heldItem);
            if (kind is null || (kind.HungerRestore <= 0 && kind.ThirstRestore <= 0)) continue;
            if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
            if (kind.HungerRestore > 0) p.Hunger = Math.Max(0, p.Hunger - kind.HungerRestore);
            if (kind.ThirstRestore > 0) p.Thirst = Math.Max(0, p.Thirst - kind.ThirstRestore);
            p.NeedsSave = true;
            bool drink = kind.UseDoes == "drink";
            SendHands(p, drink ? "You drink." : "You eat.");
            HeardAt(drink ? "player/drink" : "player/eat", p.X, p.Y, p.Z);
            return true;
        }
        return false;
    }

    // ---------- riding (simplified vehicle) ----------

    private void DoRide(ConnectedPlayer p, JsonElement root)
    {
        if (p.RidingKind.Length == 0) return;
        if (Num(root, "drive") > 0)
        {
            p.RideSpeed = Math.Min(Vehicle.MaxSpeed, p.RideSpeed + Vehicle.PedalBoost);
            p.RidePedalUntil = _tick + 16;
            if (_tick >= p.NextRidePedalSound) { p.RidePendingSounds |= VehicleEvent.Drive; p.NextRidePedalSound = _tick + 24; }
        }
        if (Num(root, "brake") > 0)
        {
            p.RideBraking = true; p.RidePedalUntil = 0;
            if (p.RideSpeed > Vehicle.MinSpeed && _tick >= p.NextRideBrakeSound)
            { p.RidePendingSounds |= VehicleEvent.Brake; p.NextRideBrakeSound = _tick + 24; }
        }
        double steer = Num(root, "steer");
        if (steer != 0)
        {
            p.RideHeading = MovementUtil.Norm(p.RideHeading + steer * 45);
            if (Bool(root, "announce")) AnnounceTurn(p, p.RideHeading);
        }
    }

    private void AnnounceTurn(ConnectedPlayer p, double heading) =>
        NoticeWithSound(p, Compass.Direction(heading), "ui/onposition");

    // Use one ordered channel for mount, sampled physics and dismount, so delayed
    // speed updates cannot restart an ended ride. Idle riders send no samples.
    private void SendRideAudio(ConnectedPlayer p, string kind, bool on, VehicleEvent force = VehicleEvent.None)
    {
        double speed = on ? Math.Round(p.RideSpeed, 1) : 0;
        bool pedalling = on && p.RidePedalUntil > _tick;
        string surface = WeatherSurface(p.X, p.Y, p.Z);
        VehicleEvent cues = p.RidePendingSounds | force;
        if (cues == VehicleEvent.None && _tick < p.NextRideAudio) return;
        p.NextRideAudio = _tick + 6;
        double obstacle = on && speed > Vehicle.MinSpeed ? World.ClearAhead(p.X, p.Y, p.Z, p.RideHeading) : -1;
        double radar = obstacle < 0 ? -1 : Math.Round(obstacle * WorldMath.UnitM, 2);
        if (cues == VehicleEvent.None && speed == p.RideAudioSpeed && pedalling == p.RideAudioPedalling &&
            surface == p.RideAudioSurface && radar == p.RideAudioRadar) return;
        p.RideAudioSpeed = speed; p.RideAudioPedalling = pedalling; p.RideAudioSurface = surface; p.RideAudioRadar = radar;
        p.RidePendingSounds = VehicleEvent.None;
        Send(p.PeerId, Packet(Protocol.Riding, ("on", on), ("kind", kind), ("speed", speed),
            ("pedalling", pedalling), ("surface", surface), ("sfx", (int)cues), ("radar_metres", radar),
            ("events", (cues & VehicleEvent.Thrown) != 0 ? "thrown" : "")), Protocol.ChannelEvent);
    }

    private void BeginRideAudio(ConnectedPlayer p)
    {
        p.RidePedalUntil = p.NextRidePedalSound = p.NextRideBrakeSound = 0;
        p.RidePendingSounds = VehicleEvent.None;
        SendRideAudio(p, p.RidingKind, true, VehicleEvent.Started);
    }

    private void DoMount(ConnectedPlayer p)
    {
        if (p.RidingKind.Length > 0) { Notice(p, "You are already riding."); return; }
        if (p.legBroken) { Notice(p, "Not on that leg."); return; }
        // The original way: from the saddle — sit first, with something
        // rideable in a hand. The bike leaves your hand; it is under you.
        for (int hand = 0; hand < 2; hand++)
        {
            string what = hand == 0 ? p.LeftHand : p.RightHand;
            if (what.Length == 0) continue;
            ItemKind? kind = Items.KindOf(what);
            if (kind is null || !kind.Has("rideable")) continue;
            if (!p.Sitting) { Notice(p, "Sit down first, then get on."); return; }
            if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
            _containers.Remove((p.PeerId, hand));
            p.Sitting = false;
            if (Physics.CharacterExists(p.CharacterHandle)) { Physics.RemoveCharacter(p.CharacterHandle); p.CharacterHandle = -1; }
            p.RidingKind = what;
            p.RideSpeed = 0; p.RideProgress = 0; p.RideHeading = p.FacingDouble;
            BeginRideAudio(p);
            SendHands(p, $"You get on {kind.DisplayName}. Pedal to speed up, brake to slow down, steer with your turn keys, and get off when stopped.");
            return;
        }
        // Standing beside one also works — a deliberate accessibility
        // deviation from the sit-first rule, recorded in the changelog.
        LooseItem? vehicle = Items.Loose.Where(v => v.Z == p.Z && v.Within(p.X, p.Y, 2) &&
                Items.KindOf(v.ItemKind) is { } k && (k.ItemClass == "vehicle" || k.Has("rideable")))
            .OrderBy(v => v.DistanceTo(p.X, p.Y)).FirstOrDefault();
        if (vehicle is null || Items.KindOf(vehicle.ItemKind) is not { } looseKind)
        { Notice(p, "There is nothing here to ride. Hold something rideable and sit down, or stand beside a vehicle."); return; }
        Items.Remove(vehicle);
        if (Physics.CharacterExists(p.CharacterHandle)) { Physics.RemoveCharacter(p.CharacterHandle); p.CharacterHandle = -1; }
        p.RidingKind = vehicle.ItemKind;
        p.RideSpeed = 0; p.RideProgress = 0; p.RideHeading = p.FacingDouble;
        BeginRideAudio(p);
        Notice(p, $"You get on {looseKind.DisplayName}.");
    }

    private void DoDismount(ConnectedPlayer p)
    {
        if (p.RidingKind.Length == 0) { Notice(p, "You are not riding anything."); return; }
        if (p.RideSpeed > Vehicle.MinSpeed)
        {
            // Getting off moving is not refused — you keep your speed
            // and the ground takes it back. We model the outcome: a
            // stumble at low speed, a fall at high speed.
            double speed = p.RideSpeed;
            string vehicle = p.RidingKind;
            p.RidingKind = ""; p.RideSpeed = 0; p.RideProgress = 0;
            if (Physics.VehicleExists(p.RideBody)) { Physics.RemoveVehicle(p.RideBody); p.RideBody = -1; }
            Items.Place(vehicle, p.X, p.Y, p.Z);
            p.RidePendingSounds = VehicleEvent.None;
            SendRideAudio(p, vehicle, false, VehicleEvent.Stopped | (speed >= Vehicle.ThrowSpeed ? VehicleEvent.Thrown : VehicleEvent.None));
            if (speed >= Vehicle.ThrowSpeed)
            {
                p.Health = Math.Max(1, p.Health - (100 + (int)((speed - Vehicle.ThrowSpeed) * 50.0)));
                Notice(p, $"You come off {Items.DisplayOf(vehicle)} too fast and hit the ground hard.");
            }
            else Notice(p, $"You hop off {Items.DisplayOf(vehicle)} and stumble to a stop.");
            return;
        }
        if (Physics.VehicleExists(p.RideBody)) { Physics.RemoveVehicle(p.RideBody); p.RideBody = -1; }
        Items.Place(p.RidingKind, p.X, p.Y, p.Z);
        p.RidePendingSounds = VehicleEvent.None;
        SendRideAudio(p, p.RidingKind, false, VehicleEvent.Stopped);
        Notice(p, $"You get off {Items.DisplayOf(p.RidingKind)}.");
        p.RidingKind = "";
    }

    // ---------- spire ----------

    /// <summary>The sweep sense: march the facing direction and report
    /// the first thing met — a wall, an item, another person — in
    /// world units. The client's measurement setting decides how the
    /// distance is said; the server only ever sends units.</summary>
    private void DoSpire(ConnectedPlayer p)
    {
        int heading = Movement.HeadingFrom(p.Facing, 1, 0);
        int dx = Movement.HeadingDx(heading), dy = Movement.HeadingDy(heading);
        for (int dist = 1; dist <= 40; dist++)
        {
            int x = p.X + dx * dist, y = p.Y + dy * dist;
            if (Items.AtTile(x, y, p.Z) is { } item)
            { Send(p.PeerId, Packet(Protocol.Peeked, ("x", x), ("y", y), ("z", p.Z), ("kind", "item"), ("name", item.Describe()), ("sound", ""), ("distance", dist), ("purpose", "spire")), Protocol.ChannelEvent); return; }
            ConnectedPlayer? other = _peers.Values.FirstOrDefault(o => o.Playing && o.PeerId != p.PeerId && o.X == x && o.Y == y);
            if (other is not null)
            { Send(p.PeerId, Packet(Protocol.Peeked, ("x", x), ("y", y), ("z", p.Z), ("kind", "player"), ("name", other.Name), ("sound", ""), ("distance", dist), ("purpose", "spire")), Protocol.ChannelEvent); return; }
            if (World.SolidAt(x, y, p.Z) is { } solid)
            { Send(p.PeerId, Packet(Protocol.Peeked, ("x", x), ("y", y), ("z", p.Z), ("kind", "wall"), ("name", solid.Name), ("sound", "walls/" + solid.Material), ("distance", dist), ("purpose", "spire")), Protocol.ChannelEvent); return; }
        }
        Send(p.PeerId, Packet(Protocol.Peeked, ("x", p.X + dx * 40), ("y", p.Y + dy * 40), ("z", p.Z), ("kind", "empty"), ("name", "nothing"), ("sound", ""), ("distance", 40), ("purpose", "spire")), Protocol.ChannelEvent);
    }
}

/// <summary>Containers, riding physics and the Builder — the parts of
/// the parity sweep that were simplified in Phase 6, at full strength.</summary>
public sealed partial class GameServer
{
    /// <summary>A container you are holding is an object with its own
    /// counted contents and its own heat progress — not a view of the
    /// bag. Contents live here, keyed by player and hand, and survive
    /// cooking exactly because the pan is a thing, not a number.</summary>
    public sealed class ContainerState
    {
        public required string Kind;
        public Inventory Contents = new();
        public int HeatTicks, BurnTicks;
    }

    private readonly Dictionary<(ulong Peer, int Hand), ContainerState> _containers = new();

    public ContainerState? ContainerOf(ConnectedPlayer p, int hand) =>
        _containers.TryGetValue((p.PeerId, hand), out ContainerState? c) ? c : null;

    private ContainerState EnsureContainer(ConnectedPlayer p, int hand, string kind)
    {
        if (_containers.TryGetValue((p.PeerId, hand), out ContainerState? c) && c.Kind == kind) return c;
        var made = new ContainerState { Kind = kind };
        _containers[(p.PeerId, hand)] = made;
        return made;
    }

    /// <summary>What `interact` (T) does, in the original order: a
    /// recipe two hands satisfy, then putting a held thing into a held
    /// container, then a container and an empty hand (take out what is
    /// inside, or hear what is inside), then the bag-craft list.</summary>
    private void DoInteract(ConnectedPlayer p)
    {
        if (HoldsOpenCraftingBook(p)) { OpenCraftingBook(p); return; }
        // 1. Two actual held objects, one recipe, in either order.
        if (!FeatureOn("craft")) { Notice(p, "Crafting is paused in this world."); return; }
        foreach (var (name, found) in _recipes)
        {
            if (p.LeftHand.Length == 0 || p.RightHand.Length == 0 || found.Requires.Values.Sum() != 2) continue;
            bool handsMatch = found.Requires.TryGetValue(p.LeftHand, out int leftCount) &&
                (p.LeftHand == p.RightHand ? leftCount == 2 :
                    leftCount == 1 && found.Requires.TryGetValue(p.RightHand, out int rightCount) && rightCount == 1);
            if (!handsMatch) continue;
            p.LeftHand = name; p.RightHand = "";
            _containers.Remove((p.PeerId, 1));
            if (found.Makes > 1) p.Carrying.Add(name, found.Makes - 1);
            p.NeedsSave = true;
            SendHands(p, $"You make {Items.DisplayOf(name)}.");
            HeardAt("ui/notify", p.X, p.Y, p.Z);
            return;
        }
        // 2. Container in one hand, something in the other: put it in.
        for (int hand = 0; hand < 2; hand++)
        {
            string vessel = hand == 0 ? p.LeftHand : p.RightHand;
            string other = hand == 0 ? p.RightHand : p.LeftHand;
            if (vessel.Length == 0 || other.Length == 0) continue;
            if (Items.KindOf(vessel) is not { } kind || !kind.Has("containing")) continue;
            if (ContainerOf(p, 1 - hand) is { Contents.Total: > 0 })
            {
                Notice(p, "Empty the other container first so its contents are not lost.");
                return;
            }
            ContainerState box = EnsureContainer(p, hand, vessel);
            box.Contents.Add(other);
            if (hand == 0) p.RightHand = ""; else p.LeftHand = "";
            _containers.Remove((p.PeerId, 1 - hand));
            p.NeedsSave = true;
            SendHands(p, $"You put {Items.DisplayOf(other)} in {Items.DisplayOf(vessel)}.");
            return;
        }
        // 3. Container and an empty hand: take the first thing out.
        for (int hand = 0; hand < 2; hand++)
        {
            string vessel = hand == 0 ? p.LeftHand : p.RightHand;
            string other = hand == 0 ? p.RightHand : p.LeftHand;
            if (vessel.Length == 0 || other.Length > 0) continue;
            if (Items.KindOf(vessel) is not { } kind || !kind.Has("containing")) continue;
            ContainerState box = EnsureContainer(p, hand, vessel);
            if (box.Contents.Kinds == 0) { Notice(p, $"{Items.DisplayOf(vessel)} is empty."); return; }
            string first = box.Contents.Names[0];
            box.Contents.Take(first);
            if (hand == 0) p.RightHand = first; else p.LeftHand = first;
            p.NeedsSave = true;
            SendHands(p, $"You take {Items.DisplayOf(first)} out of {Items.DisplayOf(vessel)}. It holds {box.Contents.Total} more things.");
            return;
        }
        if ((p.LeftHand == CraftingBookKind || p.RightHand == CraftingBookKind) &&
            p.LeftHand.Length > 0 && p.RightHand.Length > 0)
        {
            Notice(p, "Free your other hand to open the crafting book.");
            return;
        }
        // 4. Nothing in the hands decides it: what could you make?
        DoCraft(p, default);
    }

    // ---------- riding: the vehicle model, not a speed flag ----------

    /// <summary>Per-tick riding. The measured speed model is unchanged —
    /// pedal boost 2 m/s, coast 1.5 m/s², brake 8 m/s², 15 m/s top — but
    /// the bike is a real body now: Jolt resolves where it actually ends
    /// up, a wall it can glance off slows rather than always stopping it,
    /// ledges drop it, and a crash is judged by the closing speed along
    /// the contact normal. The gs_body harm constants are verbatim.
    /// Position still lands on whole tiles for the wire and saves.</summary>
    private void StepBodies()
    {
        var driven = new List<(ConnectedPlayer P, double VX, double VY, double VZ)>();
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing || p.RidingKind.Length == 0) continue;
            EnsurePhysicsWorld();
            if (!Physics.VehicleExists(p.RideBody))
                p.RideBody = Physics.AddVehicle(p.X, p.Y, p.Z);
            p.RideSpeed = Math.Max(0, p.RideSpeed - Vehicle.CoastDecayPerSecond / 60.0);
            if (p.RideBraking) p.RideSpeed = Math.Max(0, p.RideSpeed - Vehicle.BrakeDecayPerSecond / 60.0);
            p.RideBraking = false;
            if (_snowDepth >= 0.16 && WeatherSurface(p.X, p.Y, p.Z) == "snow")
                p.RideSpeed = Math.Min(6.0, Math.Max(0, p.RideSpeed - 2.5 / 60.0));
            if (p.RideSpeed < Vehicle.MinSpeed) p.RideSpeed = 0;
            double rad = p.RideHeading * Math.PI / 180.0;
            double vx = Math.Sin(rad) * p.RideSpeed, vy = Math.Cos(rad) * p.RideSpeed;
            Physics.SetVehicleVelocity(p.RideBody, vx, vy);
            VehicleState current = Physics.GetVehicle(p.RideBody);
            WarnOfBike(p, current, vx, vy);
            driven.Add((p, vx, vy, current.VZ));
        }
        DriveCharacters();
        if (driven.Count == 0 && !_peers.Values.Any(q => q.Playing && Physics.CharacterExists(q.CharacterHandle))) return;
        SyncLooseBodies();
        StepResult stepResult = Physics.Step();
        SyncLoosePositions();
        List<(int Handle, Impact Impact)> hits = stepResult.VehicleHits;
        PostCharacters(stepResult.Characters);

        foreach ((ConnectedPlayer p, double vx, double vy, double vz) in driven)
        {
            if (!Physics.VehicleExists(p.RideBody)) continue;
            double crash = 0, landing = 0;
            Impact worst = default;
            foreach ((int handle, Impact impact) in hits)
            {
                if (handle != p.RideBody) continue;
                double horizontal = Math.Abs(vx * impact.NX + vy * impact.NY);
                if (impact.NZ < 0.7 && horizontal >= 2.5 && !string.IsNullOrEmpty(impact.NpcId))
                    RegisterCreatureImpact(p, impact.NpcId, horizontal * 3.8);
                if (impact.NZ < 0.7 && horizontal > crash) { crash = horizontal; worst = impact; }
                if (impact.NZ > 0.7) landing = Math.Max(landing, Math.Abs(vz * impact.NZ));
            }

            VehicleState st = Physics.GetVehicle(p.RideBody);
            if (crash >= 1.0 && worst.Material.Length > 0)
                HeardAt(worst.Material == "person" ? "walls/standard" : "walls/" + worst.Material, (int)Math.Round(worst.X), (int)Math.Round(worst.Y), p.Z);
            double impactSpeed = Math.Max(crash, landing);
            if (impactSpeed >= Vehicle.ThrowSpeed)
            {
                // gs_body crash model: 100 base + 50 per m/s over.
                int harm = 100 + (int)((impactSpeed - Vehicle.ThrowSpeed) * 50.0);
                RegisterRibFracture(p, crash);
                RegisterArmFracture(p, landing);
                if (FeatureOn("injuries") && impactSpeed >= 12.0 && !p.legBroken)
                { p.legBroken = true; p.BoneTicksLeft = 60 * 60 * 6; }
                p.Health = Math.Max(1, p.Health - harm);
                p.NeedsSave = true;
                string vehicle = p.RidingKind;
                p.RidingKind = ""; p.RideSpeed = 0; p.RideProgress = 0;
                Physics.RemoveVehicle(p.RideBody); p.RideBody = -1;
                SyncRiderTile(p, st);
                Items.Place(vehicle, p.X, p.Y, p.Z);
                p.RidePendingSounds = VehicleEvent.None;
                SendRideAudio(p, vehicle, false, VehicleEvent.Crash | VehicleEvent.Thrown | VehicleEvent.Stopped);
                Notice(p, $"You are thrown from {Items.DisplayOf(vehicle)} and hit the ground hard.");
                continue;
            }
            if (crash >= 1.0)
            { Notice(p, $"You bump into {worst.Name}."); p.RidePendingSounds |= VehicleEvent.Crash; }
            if (landing > 6.0)
            {
                // The standing fall rule, verbatim: safe to 6 m/s, then 80
                // health per m/s over, and the leg breaks at 9 m/s.
                int harm = (int)((landing - 6.0) * 80.0);
                p.Health = Math.Max(1, p.Health - harm);
                p.NeedsSave = true;
                Notice(p, "That landing hurt.");
                if (FeatureOn("injuries") && landing > 9.0 && !p.legBroken)
                { p.legBroken = true; p.BoneTicksLeft = 60 * 60 * 6; Notice(p, "Your leg is broken."); }
            }

            // The body's own answer is the speed now: a wall it glanced
            // off slowed it, a full stop is the wall's, not a rule's.
            p.RideSpeed = Math.Sqrt(st.VX * st.VX + st.VY * st.VY);
            SyncRiderTile(p, st);
            SendRideAudio(p, p.RidingKind, true);
        }
    }

    /// <summary>The tile world stays the authority: a rider's spoken and
    /// saved position is the whole tile the body is over, judged by its
    /// underside so floors and platforms answer the height.</summary>
    private void SyncRiderTile(ConnectedPlayer p, VehicleState st)
    {
        int nx = (int)Math.Floor(st.X), ny = (int)Math.Floor(st.Y);
        int nz = Math.Max(0, (int)Math.Round(st.Z) - 1);
        if ((nx, ny, nz) == (p.X, p.Y, p.Z)) return;
        if (World.SolidAt(nx, ny, nz) is not null || !World.InsideBounds(nx, ny, nz)) return;
        p.X = nx; p.Y = ny; p.Z = nz;
        p.PositionNeedsSave = true;
        SendState(p);
    }
}

/// <summary>Vehicle constants, measured ones from the original
/// the original vehicle model rather than invented numbers.</summary>
public static class Vehicle
{
    public const double MinSpeed = 0.05;
    public const double PedalBoost = 2.0;          // m/s per pedal
    public const double MaxSpeed = 15.0;           // m/s, bicycle
    public const double CoastDecayPerSecond = 1.5;
    public const double BrakeDecayPerSecond = 8.0;
    public const double CrashBounce = 0.5;
    public const double ThrowSpeed = 8.0;          // m/s: at or above, a crash throws you
}

/// <summary>
/// The Builder's server half and the content rules. Everything the
/// server treats as content — items, NPCs, recipes, the map itself,
/// and the tuning rules — lives in data files under the server
/// directory and can be created from in-game by staff. Code holds
/// behaviour; data holds the world. Nothing content-shaped is
/// hardcoded any more: if it can be built, it is a file.
/// </summary>
public sealed partial class GameServer
{
    private string RulesPath => Path.Combine(_serverDir, "data", "rules.json");

    private void LoadRules()
    {
        try
        {
            if (!File.Exists(RulesPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(RulesPath));
            JsonElement r = doc.RootElement;
            if (r.TryGetProperty("thirst_per_minute", out JsonElement t)) ThirstPerMinute = t.GetDouble();
            if (r.TryGetProperty("hunger_per_minute", out JsonElement h)) HungerPerMinute = h.GetDouble();
        }
        catch (Exception ex) { Log.Add("rules: " + ex.Message); }
    }

    public bool IsStaff(ConnectedPlayer p) => CanEditWorld(p);

    private static bool SafeContentId(string value) => value.Length is >= 2 and <= 56 &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');

    /// <summary>One builder operation. Staff only — checked here, on
    /// the server, never trusted from the client's say-so. Every verb
    /// writes the same data file a developer would write by hand, then
    /// loads it live: what you build exists in the world immediately.</summary>
    private void DoBuild(ConnectedPlayer p, JsonElement root)
    {
        if (!IsStaff(p)) { Notice(p, "The builder requires Worldwright or Keystone rank."); return; }
        string op = Str(root, "op").ToLowerInvariant();
        try
        {
            switch (op)
            {
                case "item":
                {
                    string name = Str(root, "name").ToLowerInvariant().Replace(' ', '_');
                    if (!SafeContentId(name) || !double.IsFinite(Num(root, "weight")) || Num(root, "weight") is < 0 or > 200)
                    { Notice(p, "Give the item a simple name and a weight from 0 to 200 kilograms."); return; }
                    if (Items.KindOf(name) is not null) { Notice(p, "That item exists. Open the live editor to change it."); return; }
                    var item = new Dictionary<string, object?>
                    {
                        ["name"] = name,
                        ["display"] = WorkText(Str(root, "display"), 70) ? Str(root, "display") : name,
                        ["description"] = Str(root, "description"),
                        ["class"] = Str(root, "class"),
                        ["weight"] = Num(root, "weight"),
                        ["flags"] = Str(root, "flags").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    };
                    string path = Path.Combine(_itemsDir, name + ".json");
                    Directory.CreateDirectory(_itemsDir);
                    if (!OpenWorld.Engine.Storage.AtomicTextFile.TryWrite(path, JsonSerializer.Serialize(item, new JsonSerializerOptions { WriteIndented = true })))
                    { Notice(p, "The item change could not be saved."); return; }
                    Items.LoadFile(path);
                    Notice(p, $"Saved the item {name}. It can now be placed and used in the world.");
                    Log.Add($"BUILD {p.Name} item {name}");
                    return;
                }
                case "npc":
                {
                    string name = Str(root, "name");
                    string id = name.ToLowerInvariant().Replace(' ', '_');
                    double x = Num(root, "x"), y = Num(root, "y");
                    if (!SafeContentId(id) || x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue ||
                        !double.IsFinite(x) || !double.IsFinite(y) || !World.Passable((int)x, (int)y, 0))
                    { Notice(p, "Use a simple name and coordinates at a clear ground tile."); return; }
                    if (Npcs.All.Any(n => n.Id == id)) { Notice(p, "That person exists. Open the live editor to change dialogue."); return; }
                    var npc = new Dictionary<string, object?>
                    {
                        ["id"] = id, ["name"] = name,
                        ["at"] = new Dictionary<string, object?> { ["x"] = (int)Num(root, "x"), ["y"] = (int)Num(root, "y") },
                        ["says"] = new Dictionary<string, object?> { ["default"] = Str(root, "says") }
                    };
                    string path = Path.Combine(_npcsDir, id + ".json");
                    Directory.CreateDirectory(_npcsDir);
                    if (!OpenWorld.Engine.Storage.AtomicTextFile.TryWrite(path, JsonSerializer.Serialize(npc, new JsonSerializerOptions { WriteIndented = true })))
                    { Notice(p, "The person could not be saved."); return; }
                    Npcs.LoadFile(path);
                    RefreshFeatureEntities();
                    Notice(p, $"Saved {name}. They are now standing in the world.");
                    Log.Add($"BUILD {p.Name} npc {id}");
                    return;
                }
                case "recipe":
                {
                    string name = Str(root, "name").ToLowerInvariant().Replace(' ', '_');
                    if (!SafeContentId(name)) { Notice(p, "Give the recipe a simple name first."); return; }
                    if (_recipes.ContainsKey(name)) { Notice(p, "That recipe exists. Open the live editor to change it."); return; }
                    if (!TryBuildNeeds(Str(root, "requires").ToLowerInvariant(), out var requires) || requires.Keys.Any(n => Items.KindOf(n) is null))
                    { Notice(p, "Use existing ingredient IDs and whole counts, like mud:1, dirt:1."); return; }
                    if (!BuildNumber(root, "makes", 1, 100, out double makes) || makes != Math.Truncate(makes))
                    { Notice(p, "Use a whole output count from 1 to 100."); return; }
                    var recipe = new Dictionary<string, object?>
                    { ["recipe"] = name, ["requires"] = requires, ["makes"] = (int)makes };
                    string path = Path.Combine(_recipesDir, name + ".json");
                    Directory.CreateDirectory(_recipesDir);
                    if (!OpenWorld.Engine.Storage.AtomicTextFile.TryWrite(path, JsonSerializer.Serialize(recipe, new JsonSerializerOptions { WriteIndented = true })))
                    { Notice(p, "The recipe could not be saved."); return; }
                    LoadRecipeFile(path);
                    Notice(p, $"Saved the recipe {name}. Hands and bags can make it now.");
                    Log.Add($"BUILD {p.Name} recipe {name}");
                    return;
                }
                case "map":
                {
                    var (summary, change) = PrepareMapAddition(Str(root, "statement"));
                    if (change is null) { Notice(p, summary); return; }
                    if (!change()) { Notice(p, "The map could not be saved. Nothing was applied."); return; }
                    _liveEditVersion++;
                    Notice(p, "Applied live and saved. " + summary);
                    Log.Add($"BUILD {p.Name} map {summary}");
                    return;
                }
                case "rules":
                {
                    if (!BuildNumber(root, "thirst_per_minute", 0, 120, out double t) || !BuildNumber(root, "hunger_per_minute", 0, 120, out double h))
                    { Notice(p, "Use numbers from 0 to 120 for survival rates."); return; }
                    var (summary, change) = BuildDraft("rules", "", JsonSerializer.SerializeToElement(new { thirst = t, hunger = h }));
                    if (change is null || !change()) { Notice(p, "The rules could not be saved."); return; }
                    _liveEditVersion++;
                    Notice(p, "Applied live and saved. " + summary);
                    return;
                }
                default:
                    Notice(p, "Builders can make: item, npc, recipe, map, rules.");
                    return;
            }
        }
        catch (Exception ex)
        {
            Notice(p, "That could not be saved: " + ex.Message);
            Log.Add("BUILD failed: " + ex.Message);
        }
    }

    private void LoadRecipeFile(string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            JsonElement root = doc.RootElement;
            string name = root.GetProperty("recipe").GetString() ?? "";
            var requires = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty need in root.GetProperty("requires").EnumerateObject())
                requires[need.Name.ToLowerInvariant()] = need.Value.GetInt32();
            int makes = root.TryGetProperty("makes", out JsonElement m) ? m.GetInt32() : 1;
            string category = Str(root, "category").Trim();
            if (category.Length is 0 or > 80) category = "Other";
            string[] guide = root.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array
                ? steps.EnumerateArray().Where(step => step.ValueKind == JsonValueKind.String)
                    .Select(step => step.GetString()!.Trim()).Where(step => step.Length is > 0 and <= 500).Take(30).ToArray()
                : [];
            _recipes[name.ToLowerInvariant()] = (requires, makes);
            _recipeGuide[name.ToLowerInvariant()] = (category, guide);
        }
        catch (Exception ex) { Log.Add($"recipes: {Path.GetFileName(file)}: {ex.Message}"); }
    }
}

/// <summary>
/// People, privately: the online list, private messages, muting and
/// blocking. The rules the players asked for, exactly:
///  - Muted: they can still send you private messages, but nothing
///    arrives while the mute holds. Unmute, and everything they sent
///    in the meantime is delivered, in order. The sender is never
///    told — a mute is silent by design.
///  - Blocked: they cannot send you private messages at all, and the
///    sender is told plainly: "You have been blocked by X."
/// Both lists live on the account, so they persist between sessions.
/// </summary>
public sealed partial class GameServer
{
    private static HashSet<string> ParseNameList(string csv) =>
        new(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);

    private void LoadSocial(ConnectedPlayer p)
    {
        p.BlockedNames = ParseNameList(p.Account.BlockedList);
        p.MutedNames = ParseNameList(p.Account.MutedList);
    }

    private void SaveSocial(ConnectedPlayer p)
    {
        p.Account.BlockedList = string.Join(",", p.BlockedNames);
        p.Account.MutedList = string.Join(",", p.MutedNames);
    }

    private void DoOnline(ConnectedPlayer p)
    {
        var entries = _peers.Values
            .Where(o => o.Playing && o.PeerId != p.PeerId)
            .Select(o => $"{o.Name},{(p.MutedNames.Contains(o.Account.Name) ? 1 : 0)},{(p.BlockedNames.Contains(o.Account.Name) ? 1 : 0)}");
        Send(p.PeerId, Packet(Protocol.OnlineReply, ("list", string.Join(";", entries))), Protocol.ChannelEvent);
    }

    private void DoPrivate(ConnectedPlayer p, JsonElement root)
    {
        string to = Str(root, "to");
        string text = ChatRules.Clamp(Str(root, "text"));
        if (text.Length == 0) return;
        ConnectedPlayer? target = _peers.Values.FirstOrDefault(o =>
            o.Playing && string.Equals(o.Name, to, StringComparison.OrdinalIgnoreCase));
        if (target is null) { Notice(p, $"{to} is not online."); return; }
        if (target.BlockedNames.Contains(p.Account.Name))
        {
            Notice(p, $"You have been blocked by {target.Name}.");
            return;
        }
        if (target.MutedNames.Contains(p.Account.Name))
        {
            target.PendingPms.Add((p.Name, text)); // held, silently, until unmute
            Notice(p, "Message sent.");
            return;
        }
        Send(target.PeerId, Packet(Protocol.Private, ("who", p.Name), ("text", text)), Protocol.ChannelEvent);
        Notice(p, $"Message to {target.Name} sent.");
    }

    private void DoSocial(ConnectedPlayer p, JsonElement root)
    {
        string name = Str(root, "name");
        ConnectedPlayer? target = _peers.Values.FirstOrDefault(o =>
            string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
        string key = target?.Account.Name ?? name.ToLowerInvariant();
        if (key.Length == 0 || key == p.Account.Name) return;
        bool mute = Bool(root, "mute"), block = Bool(root, "block");
        bool wasMuted = p.MutedNames.Contains(key);
        if (mute) p.MutedNames.Add(key); else p.MutedNames.Remove(key);
        if (block) p.BlockedNames.Add(key); else p.BlockedNames.Remove(key);
        if (block)
            p.PendingPms.RemoveAll(m => string.Equals(m.From, name, StringComparison.OrdinalIgnoreCase));
        SaveSocial(p);
        p.NeedsSave = true;
        Notice(p, block ? $"{name} is blocked. They cannot send you private messages."
                : mute ? $"{name} is muted. Their private messages will wait quietly."
                : $"{name} is neither muted nor blocked.");
        // Unmuting delivers everything that waited, in the order it came.
        if (wasMuted && !mute)
        {
            var waiting = p.PendingPms.Where(m => string.Equals(m.From, name, StringComparison.OrdinalIgnoreCase)).ToList();
            p.PendingPms.RemoveAll(m => string.Equals(m.From, name, StringComparison.OrdinalIgnoreCase));
            foreach (var (from, text) in waiting)
                Send(p.PeerId, Packet(Protocol.Private, ("who", from), ("text", text)), Protocol.ChannelEvent);
            if (waiting.Count > 0) Notice(p, $"{waiting.Count} held message{(waiting.Count == 1 ? "" : "s")} from {name} arrived.");
        }
    }
}

/// <summary>
/// Audit additions: verbs the original server had that the port was
/// missing, found by reading the old dispatch table line by line.
/// Jump/climb use the original constants (jump velocity 4 m/s,
/// gravity 9.81, climb step 1 unit); posture refuses movement the way
/// the original refused it ("Stand up first.").
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Bodies mend: ten health every three seconds, and a
    /// broken leg knits in six minutes (gs_body, original numbers).</summary>
    private void StepBody()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing) continue;
            if (_tick % 180 == 0 && p.Health > 0 && p.Health < HealthMax)
                p.Health = Math.Min(HealthMax, p.Health + 10);
            if (p.ArmFractured && --p.ArmBoneTicksLeft == 0) NoticeWithSound(p, "Your arm has mended.", "player/mend");
            if (p.RibsFractured && --p.RibBoneTicksLeft == 0) NoticeWithSound(p, "Your ribs have mended.", "player/mend");
            if (p.legBroken && --p.BoneTicksLeft <= 0)
            {
                p.legBroken = false;
                NoticeWithSound(p, "Your leg has mended.", "player/mend");
            }
            if (p.skullBroken && --p.SkullBoneTicksLeft <= 0)
            {
                p.skullBroken = false;
                NoticeWithSound(p, "Your skull has mended.", "player/mend");
            }
        }
    }

    private void DoJump(ConnectedPlayer p, bool touch = false)
    {
        if (p.Airborne || p.RidingKind.Length > 0) return;
        if (p.Sitting) { Notice(p, "Stand up first."); return; }
        if (p.legBroken) { Notice(p, "Not on that leg."); return; }
        p.Airborne = true;
        p.FloorZ = p.Z;
        p.Vz = 8.0;              // 4 m/s in 50 cm units
        p.AirZ = p.Z;
        if (touch)
        {
            BeginTouchJump(p);
            HeardAt("player/jump", p.X, p.Y, p.Z);
            return;
        }
        if (Physics.CharacterExists(p.CharacterHandle)) { Physics.RemoveCharacter(p.CharacterHandle); p.CharacterHandle = -1; }
        // A jump on the move travels like a real one; a standing jump
        // comes down where it went up.
        if (intendingNow(p) && p.MoveSpeed > 0.3)
            BeginMomentumFall(p, p.MoveHeading, p.MoveSpeed, 4.0, p.Z);
        HeardAt("player/jump", p.X, p.Y, p.Z);
    }

    /// <summary>Momentum through the air is simulated, not marched: the
    /// body leaves with the step's speed and heading, and the landing
    /// tile is where it first meets ground. The standing fall rules
    /// (harm constants, leg break) are untouched — only where and when
    /// the landing happens is the simulation's.</summary>
    private void BeginMomentumFall(ConnectedPlayer p, int heading, double speedMps, double vzMps, int straightDownFloor)
    {
        p.HasFallTarget = false;
        p.FloorZ = straightDownFloor;
        EnsurePhysicsWorld();
        double rad = Movement.Norm(heading) * Math.PI / 180.0;
        FallOutcome outcome = Physics.SimulateFall(p.X, p.Y, p.Z,
            Math.Sin(rad) * speedMps, Math.Cos(rad) * speedMps, vzMps);
        if (World.SolidAt(outcome.X, outcome.Y, outcome.Z) is not null ||
            !World.InsideBounds(outcome.X, outcome.Y, outcome.Z)) return;
        p.HasFallTarget = true;
        p.FallTX = outcome.X; p.FallTY = outcome.Y; p.FallTZ = outcome.Z;
        p.FloorZ = outcome.Z;
    }

    private void StepAirborne()
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing || !p.Airborne || p.TouchJumping) continue;
            p.Vz -= 19.62 / 60.0;          // 9.81 m/s^2 in units
            p.AirZ += p.Vz / 60.0;
            if (p.AirZ > p.PeakZ) p.PeakZ = p.AirZ;
            if (p.Vz < 0 && p.AirZ <= p.FloorZ)
            {
                p.AirZ = p.FloorZ; p.Airborne = false;
                p.PeakZ = p.FloorZ;
                if (p.HasFallTarget)
                {
                    p.X = p.FallTX; p.Y = p.FallTY; p.Z = p.FallTZ;
                    p.HasFallTarget = false;
                    p.PositionNeedsSave = true;
                }
                FinishJumpLanding(p, Math.Abs(p.Vz) / 2.0);
            }
        }
    }

    private void FinishJumpLanding(ConnectedPlayer p, double landingSpeed)
    {
        HeardAt($"tiles/{World.SurfaceAt(p.X, p.Y, p.Z)}/land", p.X, p.Y, p.Z);
        // gs_body, verbatim constants: safe to 6 m/s, then 80
        // health per m/s over, and the leg breaks at 9 m/s.
        if (landingSpeed > 6.0)
        {
            int harm = (int)((landingSpeed - 6.0) * 80.0);
            p.Health = Math.Max(1, p.Health - harm);
            p.NeedsSave = true;
            Notice(p, "That landing hurt.");
            RegisterArmFracture(p, landingSpeed);
            if (landingSpeed > 9.0 && !p.legBroken)
            {
                p.legBroken = true;
                p.BoneTicksLeft = 60 * 60 * 6; // six minutes to mend
                Notice(p, "Your leg is broken.");
            }
        }
        SendState(p);
    }

    private void DoClimb(ConnectedPlayer p, JsonElement root)
    {
        if (p.Sitting) { Notice(p, "Stand up first."); return; }
        WorldArea? stair = World.PlatformAt(p.X, p.Y, p.Z);
        if (stair is null) { Notice(p, "Nothing to climb here."); return; }
        if (_tick - p.LastStepTick < Movement.WalkStepTicks) return;
        p.LastStepTick = _tick;
        int want = p.Z + (Bool(root, "up") ? 1 : -1);
        int newZ = Math.Clamp(want, stair.MinZ, stair.MaxZ);
        if (newZ == p.Z) { HeardAt($"tiles/{World.SurfaceAt(p.X, p.Y, p.Z)}/land", p.X, p.Y, p.Z); return; }
        p.Z = newZ;
        p.NeedsSave = true;
        HeardAt($"tiles/{World.SurfaceAt(p.X, p.Y, p.Z)}/land", p.X, p.Y, p.Z);
        SendState(p);
    }

    private void DoDescribeItem(ConnectedPlayer p, JsonElement root)
    {
        string item = Str(root, "item").ToLowerInvariant();
        ItemKind? kind = Items.KindOf(item);
        if (kind is null) { Notice(p, "You don't know that thing."); return; }
        Notice(p, $"{kind.DisplayName}: {kind.Description} It weighs {kind.Weight:0.##} kilograms.");
    }

    private void DoDrag(ConnectedPlayer p)
    {
        if (p.DraggingId != 0)
        {
            LooseItem? held = Items.ById(p.DraggingId);
            p.DraggingId = 0;
            Notice(p, $"You let go of {held?.Describe() ?? "it"}.");
            HeardAt("player/dragstop", p.X, p.Y, p.Z);
            return;
        }
        int heading = Movement.HeadingFrom(p.Facing, 1, 0);
        LooseItem? item = Items.AtTile(p.X + Movement.HeadingDx(heading), p.Y + Movement.HeadingDy(heading), p.Z);
        if (item is null) { Notice(p, "There is nothing in front of you to drag."); return; }
        p.DraggingId = item.Id;
        Notice(p, $"You take hold of {item.Describe()}.");
        HeardAt("player/dragstart", p.X, p.Y, p.Z);
    }

    private void DoGive(ConnectedPlayer p, JsonElement root)
    {
        string to = Str(root, "to");
        string item = Str(root, "item").ToLowerInvariant();
        int count = Math.Max(1, (int)Num(root, "count"));
        ConnectedPlayer? target = _peers.Values.FirstOrDefault(o =>
            o.Playing && o.PeerId != p.PeerId && string.Equals(o.Name, to, StringComparison.OrdinalIgnoreCase) && o.Within(p.X, p.Y, 3));
        if (target is null) { Notice(p, $"{to} is not close enough."); return; }
        if (!p.Carrying.Take(item, count)) { Notice(p, "You are not carrying that."); return; }
        target.Carrying.Add(item, count);
        target.NeedsSave = true; p.NeedsSave = true;
        Notice(p, $"You give {Items.DisplayOf(item)} to {target.Name}.");
        Notice(target, $"{p.Name} gives you {Items.DisplayOf(item)}.");
        Send(target.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(target))), Protocol.ChannelEvent);
    }

    private void DoTrade(ConnectedPlayer p)
    {
        Npc? npc = Npcs.NearestWithin(p.X, p.Y, 3);
        if (npc is null) { Notice(p, "There is nobody here to trade with."); return; }
        if (npc.Buys.Count == 0) { Notice(p, $"{npc.DisplayName} is not buying anything just now."); return; }
        Notice(p, string.Join(" ", npc.Buys.Select(kv => $"{npc.DisplayName} buys {Items.DisplayOf(kv.Key)} for {kv.Value} coins.")));
    }

    private void DoSell(ConnectedPlayer p, JsonElement root)
    {
        Npc? npc = TradePartner(p, root, legacyRange: 3);
        if (npc is null || !ShopIsOpen(p, npc)) return;
        string item = Str(root, "item").ToLowerInvariant();
        if (!npc.Buys.TryGetValue(item, out int price))
        { Notice(p, "Nobody here is buying that."); return; }
        if (!p.Carrying.Take(item)) { Notice(p, "You are not carrying that."); return; }
        p.Money += price;
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Notice, ("text", $"Sold. You have {p.Money} coins."), ("money", p.Money)), Protocol.ChannelEvent);
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
    }

    private void DoJob(ConnectedPlayer p)
    {
        Npc? npc = Npcs.NearestWithin(p.X, p.Y, 5);
        if (npc is null || npc.JobResource.Length == 0) { Notice(p, "Nobody here has work for you."); return; }
        if (p.Carrying.CountOf(npc.JobResource) >= npc.JobCount)
        {
            p.Carrying.Take(npc.JobResource, npc.JobCount);
            p.Money += npc.JobPay;
            p.NeedsSave = true;
            Send(p.PeerId, Packet(Protocol.Notice, ("text", $"Work done. {npc.DisplayName} pays you {npc.JobPay} coins; you have {p.Money}."), ("money", p.Money)), Protocol.ChannelEvent);
            Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
            return;
        }
        Notice(p, npc.JobPitch.Length > 0 ? npc.JobPitch : $"Bring me {npc.JobCount} {Items.DisplayOf(npc.JobResource)} and I'll pay {npc.JobPay} coins.");
    }

    private void DoTrack(ConnectedPlayer p, JsonElement root)
    {
        string query = Str(root, "name").ToLowerInvariant();
        (string Name, int X, int Y)? best = null;
        int bestDist = int.MaxValue;
        void Consider(string name, int x, int y)
        {
            if (!name.ToLowerInvariant().Contains(query)) return;
            int d = (x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y);
            if (d < bestDist) { bestDist = d; best = (name, x, y); }
        }
        foreach (Npc npc in Npcs.All) Consider(npc.DisplayName, npc.X, npc.Y);
        foreach (ConnectedPlayer o in _peers.Values) if (o.Playing && o.PeerId != p.PeerId) Consider(o.Name, o.X, o.Y);
        foreach (LooseItem item in Items.Loose) Consider(Items.DisplayOf(item.ItemKind), item.X, item.Y);
        if (best is null) { Notice(p, $"You know nothing nearby called {query}."); return; }
        var (name, tx, ty) = best.Value;
        int dist = (int)Math.Round(Math.Sqrt(bestDist));
        int headingTo = Movement.HeadingTowards(tx - p.X, ty - p.Y);
        int rel = ((headingTo - p.Facing) % 360 + 360) % 360;
        string direction = rel switch
        {
            0 => "straight ahead", 45 => "ahead to your right", 90 => "to your right",
            135 => "behind to your right", 180 => "behind you", 225 => "behind to your left",
            270 => "to your left", 315 => "ahead to your left", _ => "ahead"
        };
        Send(p.PeerId, Packet(Protocol.Tracked, ("name", name), ("distance", dist), ("direction", direction)), Protocol.ChannelEvent);
    }
}
