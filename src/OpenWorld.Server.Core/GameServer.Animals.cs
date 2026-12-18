using System.Text.Json;
using OpenWorld.Shared;

namespace OpenWorld.Server;

public sealed partial class GameServer
{
    private const int AnimalReach = 3, AnimalSurveyRange = 28, DogCallRange = 32;
    private const int WaterSearchRange = 48;
    private const double SeekWater = 58, SeekFood = 64;
    private static readonly (int X, int Y)[] RoamOffsets = [(5, 1), (2, 5), (-4, 3), (-5, -1), (1, -4), (0, 0)];

    private IEnumerable<Npc> NearbyAnimals(ConnectedPlayer p, int range) => Npcs.All
        .Where(n => !n.CareHidden && n.Animal is not null && Math.Abs(n.Z - p.Z) <= 1 && n.Within(p.X, p.Y, range))
        .OrderBy(n => n.DistanceTo(p.X, p.Y));

    private bool AnimalWithinReach(Npc npc, ConnectedPlayer p) => npc.Z == p.Z && npc.Within(p.X, p.Y, AnimalReach) &&
        World.BlockageBetween(npc.X, npc.Y, npc.Z, p.X, p.Y, p.Z) < 0.001;

    private string DescribeAnimal(Npc npc)
    {
        AnimalState a = npc.Animal!;
        string hunger = a.Hunger >= SeekFood ? "hungry" : "not hungry";
        string thirst = a.Thirst >= 90 ? "very thirsty" : a.Thirst >= SeekWater ? "thirsty" : "not thirsty";
        string condition = a.Health == 0 ? "needs time to recover" : a.Health < 65 ? "hurt" : "healthy";
        string mood = a.AngryAt.HasValue ? a.CanDefend ? "angry" : "frightened" : "calm";
        return $"{npc.DisplayName}: {condition}, {hunger}, {thirst}, {mood}. {a.Activity}.";
    }

    private sealed record AnimalChoice(string Id, string Name, int Dx, int Dy, int Dz, string Status, bool Adoptable, bool Owned, bool IsPet);
    private sealed record AnimalSupply(string From, string Item, string Label);

    private void DoAnimal(ConnectedPlayer p, JsonElement root)
    {
        string op = Str(root, "op"), id = Str(root, "id");
        if (op == "survey")
        {
            p.AnimalSurvey = !p.AnimalSurvey;
            if (p.AnimalSurvey) SurveyAnimals(p, first: true);
            else Notice(p, "Animal locator off.");
            return;
        }
        if (op is "list" or "track_list")
        {
            var choices = NearbyAnimals(p, AnimalSurveyRange).Take(20)
                .Select(n => new AnimalChoice(n.Id, n.DisplayName, n.X - p.X, n.Y - p.Y, n.Z - p.Z, n.Animal!.Activity,
                    _petConfig?.Adoptable.Contains(n.Id) == true && !_pets.ContainsKey(n.Id) && !_petsByOwner.ContainsKey(p.Account.Name),
                    _pets.TryGetValue(n.Id, out var pet) && string.Equals(pet.Owner, p.Account.Name, StringComparison.OrdinalIgnoreCase),
                    _pets.ContainsKey(n.Id))).ToArray();
            Send(p.PeerId, Packet(Protocol.AnimalMenu, ("entries", JsonSerializer.SerializeToElement(choices)), ("facing", p.FacingDouble), ("tracking_selection", op == "track_list")), Protocol.ChannelEvent);
            return;
        }
        Npc? npc = NearbyAnimals(p, op is "inspect" or "track" ? AnimalSurveyRange : AnimalReach).FirstOrDefault(n => n.Id == id);
        if (npc?.Animal is not { } a) { Notice(p, "That animal is no longer close enough."); return; }
        if (op == "inspect") { Notice(p, DescribeAnimal(npc)); return; }
        if (op == "track")
        {
            p.AnimalSurvey = false; p.TrackKind = "animal"; p.TrackPerson = npc.Id; p.LastTrackPing = _tick;
            SendTracked(p, "start", true, npc.DisplayName, npc.X, npc.Y, npc.Z); return;
        }
        if (_pets.TryGetValue(npc.Id, out var companion) && op is ("water" or "water_options"))
        { Notice(p, "Set down a bottle or a filled mug, use the home bowl, or take the dog to water."); return; }
        if (companion is not null && (op == "attack" || companion.Owner != p.Account.Name))
        { Notice(p, "This dog is someone's pet. Leave its care to its owner."); return; }
        if (!AnimalWithinReach(npc, p) || p.Airborne || p.RidingKind.Length > 0 || p.CarryingPatient.Length > 0)
        { Notice(p, "Get beside the animal on foot, with nothing in the way."); return; }
        if (op == "attack")
        {
            if (p.Sitting || p.BalanceUntil > 0 || p.BalanceDownUntil > 0 || p.DraggingId != 0)
            { Notice(p, "Get to your feet and let go before doing that."); return; }
            if (_tick < p.NextAnimalAttack || a.Health == 0) return;
            p.NextAnimalAttack = _tick + 55;
            ApplyAnimalImpact(p, npc, p.ArmFractured ? 8 : 16);
            return;
        }
        bool water = op is "water_options" or "water";
        if (!water && op is not ("feed_options" or "feed")) return;
        if (op.EndsWith("_options", StringComparison.Ordinal))
        {
            var available = AvailableAnimalSupplies(p, a, water).Take(32).ToArray();
            Send(p.PeerId, Packet(Protocol.AnimalSupply, ("id", id), ("name", npc.DisplayName), ("op", water ? "water" : "feed"),
                ("entries", JsonSerializer.SerializeToElement(available))), Protocol.ChannelEvent);
            return;
        }
        if (a.AngryAt.HasValue && a.Health > 0) { Notice(p, $"{npc.DisplayName} is upset. Give it room to calm down first."); return; }
        if ((water ? a.Thirst : a.Hunger) < 10) { Notice(p, $"{npc.DisplayName} does not need {(water ? "water" : "food")} right now."); return; }
        string item = Str(root, "item"), from = Str(root, "from");
        if (!AvailableAnimalSupplies(p, a, water).Any(s => s.From == from && s.Item == item))
        { Notice(p, "You no longer have that suitable item there."); return; }
        string oldLeft = p.LeftHand, oldRight = p.RightHand;
        double oldHunger = a.Hunger, oldThirst = a.Thirst;
        if (from == "bag")
        {
            if (!p.Carrying.Take(item)) return;
        }
        else
        {
            int hand = from == "left" ? 0 : 1;
            if (hand == 0) p.LeftHand = ""; else p.RightHand = "";
            _containers.Remove((p.PeerId, hand));
        }
        p.NeedsSave = true;
        if (water) a.Thirst = Math.Max(0, a.Thirst - (item is "water_bottle" or "opened_water_bottle" ? 64 : 26));
        else a.Hunger = Math.Max(0, a.Hunger - Math.Clamp(Items.KindOf(item)?.HungerRestore ?? 20, 16, 50));
        if (companion is not null)
        {
            var before = companion.State;
            companion.State = before with { Bond = Math.Min(100, before.Bond + 1), Cheer = Math.Min(100, before.Cheer + 6) };
            if (!Persist(p))
            {
                a.Hunger = oldHunger; a.Thirst = oldThirst; companion.State = before;
                p.LeftHand = oldLeft; p.RightHand = oldRight;
                if (from == "bag") p.Carrying.Add(item);
                Notice(p, "Pet care could not be saved. Nothing was spent.");
                return;
            }
        }
        SendHands(p);
        Notice(p, water ? $"{npc.DisplayName} drinks the water you offer." : $"{npc.DisplayName} eats the {Items.DisplayOf(item)} you offer.");
    }

    private IEnumerable<AnimalSupply> AvailableAnimalSupplies(ConnectedPlayer p, AnimalState a, bool water)
    {
        bool Suitable(string item) => Items.KindOf(item) is not null && (water
            ? item is "water_bottle" or "opened_water_bottle" or "water" or "stored_water" or "boiled_water"
            : item is "carrot" or "bread" || item == "tuna_can" && a.Species is (AnimalSpecies.Dog or AnimalSpecies.Boar));
        if (Suitable(p.LeftHand) && ContainerOf(p, 0) is not { Contents.Total: > 0 })
            yield return new("left", p.LeftHand, Items.DisplayOf(p.LeftHand) + ", left hand");
        if (Suitable(p.RightHand) && ContainerOf(p, 1) is not { Contents.Total: > 0 })
            yield return new("right", p.RightHand, Items.DisplayOf(p.RightHand) + ", right hand");
        foreach (string item in p.Carrying.Names)
            if (Suitable(item)) yield return new("bag", item, Items.DisplayOf(item) + ", from bag");
    }

    private void RegisterCreatureImpact(ConnectedPlayer player, string id, double force)
    {
        if (!FeatureOn("injuries")) return;
        Npc? npc = Npcs.All.FirstOrDefault(n => n.Id == id && !n.CareHidden);
        if (npc?.Animal is null) { RegisterNpcInjury(player, id); return; }
        ApplyAnimalImpact(player, npc, (int)Math.Clamp(force, 6, 45));
    }

    private void ApplyAnimalImpact(ConnectedPlayer player, Npc npc, int damage)
    {
        AnimalState a = npc.Animal!;
        if (a.Health == 0) return;
        if (_pets.ContainsKey(npc.Id))
        {
            a.Health = Math.Max(10, a.Health - damage);
            Notice(player, $"{npc.DisplayName} was startled and hurt. Give the dog room to rest.");
            return;
        }
        a.Health = Math.Max(0, a.Health - damage);
        bool sameThreat = a.AngryAt == player.PeerId && a.UpsetUntil > _tick;
        a.AngryAt = a.Health > 0 ? player.PeerId : null;
        a.UpsetUntil = _tick + 18 * 60;
        if (!sameThreat) { a.DefensesLeft = 2; a.NextDefendTick = _tick + 40; }
        a.CalledBy = null;
        a.RetreatTarget = null;
        npc.WalkRoute.Clear();
        if (a.Health == 0) { a.RecoverAt = _tick + 35 * 60; a.Activity = "recovering"; }
        else a.Activity = a.CanDefend ? "defensive" : "fleeing";
        Notice(player, a.Health == 0 ? $"{npc.DisplayName} goes down and needs time to recover." :
            a.CanDefend ? $"{npc.DisplayName} is hurt and gets defensive." : $"{npc.DisplayName} is hurt and tries to flee.");
    }

    private void ForgetAnimalPeer(ulong peerId)
    {
        foreach (Npc npc in Npcs.All)
        {
            if (npc.Animal is not { } a) continue;
            if (a.AngryAt == peerId) { a.AngryAt = null; a.RetreatTarget = null; npc.WalkRoute.Clear(); }
            if (a.CalledBy == peerId) { a.CalledBy = null; npc.WalkRoute.Clear(); }
        }
    }

    private void CallNearbyDog(ConnectedPlayer p)
    {
        if (p.Airborne || p.RidingKind.Length > 0 || CallOwnDog(p)) return;
        foreach (Npc dog in NearbyAnimals(p, DogCallRange))
        {
            AnimalState a = dog.Animal!;
            if (_pets.ContainsKey(dog.Id) || a.Species != AnimalSpecies.Dog || a.Health < 20 || a.AngryAt.HasValue || a.Thirst >= SeekWater ||
                a.CallUntil > _tick && a.CalledBy.HasValue && a.CalledBy != p.PeerId) continue;
            if (dog.Within(p.X, p.Y, 2) && AnimalWithinReach(dog, p))
            { Notice(p, $"{dog.DisplayName} is already beside you."); return; }
            var reachable = ApproachTiles(dog, p).Select(goal => (Goal: goal, Route: FindAnimalRoute(dog, goal)))
                .FirstOrDefault(option => option.Route.Count > 0);
            if (reachable.Route is null) continue;
            dog.RouteTarget = reachable.Goal;
            dog.WalkRoute.Clear();
            foreach (var step in reachable.Route) dog.WalkRoute.Enqueue(step);
            a.CalledBy = p.PeerId;
            a.CallUntil = _tick + 45 * 60;
            a.Activity = "coming to the whistle";
            Notice(p, $"{dog.DisplayName} heard your whistle and is coming.");
            return;
        }
        // No dog in earshot: preserve the ordinary sound-only whistle.
    }

    private void StepAnimals()
    {
        if (_tick % 120 == 0 && FeatureOn("tracking") && KeyOn("A"))
            foreach (var listener in AllPlayers().Where(q => q.AnimalSurvey)) SurveyAnimals(listener, first: false);
        foreach (Npc npc in Npcs.All)
        {
            if (npc.Animal is not { } a || npc.CareHidden) continue;
            if (StepPet(npc, a)) continue;
            if (_tick >= a.NextNeedTick)
            {
                a.NextNeedTick = _tick + 60;
                AdvanceAnimalNeeds(npc, a);
            }
            if (a.Health == 0 || _tick < a.NextMoveTick) continue;
            a.NextMoveTick = _tick + a.WalkTicks;
            if (StepAnimalThreat(npc, a)) continue;
            if (_tick < a.DrinkUntil && IsAnimalWater(npc.X, npc.Y, npc.Z)) { a.Activity = "drinking"; continue; }
            if (a.Thirst >= SeekWater)
            {
                if (IsAnimalWater(npc.X, npc.Y, npc.Z)) { a.DrinkUntil = _tick + 120; a.Activity = "drinking"; continue; }
                if (a.WaterTarget is { } target && !IsAnimalWater(target.X, target.Y, npc.Z)) a.WaterTarget = null;
                if (a.WaterTarget is null && _tick >= a.NextWaterSearch)
                {
                    a.WaterTarget = FindAnimalWater(npc);
                    a.NextWaterSearch = _tick + 4 * 60;
                }
                if (a.WaterTarget is { } source && WalkAnimal(npc, source)) { a.Activity = "looking for water"; continue; }
                if (a.WaterTarget is not null && _tick >= a.NextWaterSearch) a.WaterTarget = null;
            }
            else a.WaterTarget = null;
            if (StepCalledDog(npc, a)) continue;
            if (a.Hunger >= SeekFood)
            {
                a.Activity = "foraging";
                if (a.Species != AnimalSpecies.Dog && IsGrazingGround(npc)) continue;
                if (a.Species == AnimalSpecies.Dog && (npc.X, npc.Y) == (a.HomeX, a.HomeY)) continue;
                if (WalkAnimal(npc, (a.HomeX, a.HomeY))) continue;
            }
            a.Activity = a.Thirst >= SeekWater ? "looking for water" : "roaming";
            var offset = RoamOffsets[a.PatrolIndex];
            var homeStop = (a.HomeX + offset.X, a.HomeY + offset.Y);
            if ((npc.X, npc.Y) == homeStop || !WalkAnimal(npc, homeStop)) a.PatrolIndex = (a.PatrolIndex + 1) % RoamOffsets.Length;
        }
    }

    private sealed record AnimalBearing(string Name, int Dx, int Dy, int Dz);

    private void SurveyAnimals(ConnectedPlayer p, bool first)
    {
        if (!first && (p.X, p.Y, p.Z) == p.LastAnimalSurvey) return;
        p.LastAnimalSurvey = (p.X, p.Y, p.Z);
        var animals = NearbyAnimals(p, AnimalSurveyRange).Take(2).ToArray();
        if (animals.Length == 0) { if (first) Notice(p, "No animals nearby. The locator will listen as you walk."); return; }
        var entries = animals.Select(n => new AnimalBearing((n.Animal!.Thirst >= SeekWater ? "Thirsty " :
            n.Animal.Hunger >= SeekFood ? "Hungry " : n.Animal.Health < 65 ? "Hurt " : "") + n.DisplayName,
            n.X - p.X, n.Y - p.Y, n.Z - p.Z)).ToArray();
        bool found = AnimalWithinReach(animals[0], p);
        Send(p.PeerId, Packet(Protocol.AnimalSurvey, ("entries", JsonSerializer.SerializeToElement(entries)), ("facing", p.FacingDouble), ("found", found)), Protocol.ChannelEvent);
        if (found) p.AnimalSurvey = false;
    }

    private void AdvanceAnimalNeeds(Npc npc, AnimalState a)
    {
        if (a.Health == 0)
        {
            if (a.RecoverAt == 0 || _tick < a.RecoverAt) return;
            a.Health = 30;
            a.RecoverAt = 0;
            a.Thirst = Math.Min(a.Thirst, 85);
            a.Hunger = Math.Min(a.Hunger, 85);
        }
        a.Hunger = Math.Min(100, a.Hunger + (a.Species == AnimalSpecies.Rabbit ? 0.48 : 0.36));
        a.Thirst = Math.Min(100, a.Thirst + a.ThirstPerSecond);
        if (a.AngryAt is null && a.Thirst >= 18 && IsAnimalWater(npc.X, npc.Y, npc.Z))
        {
            a.Thirst = Math.Max(0, a.Thirst - 34);
            if (a.Thirst >= 18) a.DrinkUntil = _tick + 75;
        }
        if (a.AngryAt is null && a.Hunger >= SeekFood && (a.Species == AnimalSpecies.Dog
                ? (npc.X, npc.Y) == (a.HomeX, a.HomeY) : IsGrazingGround(npc)))
            a.Hunger = Math.Max(0, a.Hunger - 19);
        if (a.Thirst >= 94 || a.Hunger >= 97)
        {
            a.Health = Math.Max(0, a.Health - 2);
            if (a.Health == 0) { a.RecoverAt = _tick + 35 * 60; a.Activity = "recovering"; a.AngryAt = null; a.CalledBy = null; }
        }
        else if (a.Thirst < 68 && a.Hunger < 76) a.Health = Math.Min(100, a.Health + 1);
    }

    private bool StepAnimalThreat(Npc npc, AnimalState a)
    {
        if (a.AngryAt is null) return false;
        if (_tick >= a.UpsetUntil || !_peers.TryGetValue(a.AngryAt.Value, out var threat) || !threat.Playing ||
            !npc.Within(threat.X, threat.Y, 20) || Math.Abs(npc.Z - threat.Z) > 1)
        { a.AngryAt = null; a.RetreatTarget = null; return false; }
        if (a.CanDefend && a.DefensesLeft > 0 && a.Health >= 20 && a.Thirst < 90 && npc.Within(threat.X, threat.Y, 8))
        {
            a.Activity = "defensive";
            if (AnimalWithinReach(npc, threat))
            {
                if (!threat.Airborne && _tick >= a.NextDefendTick)
                {
                    threat.Health = Math.Max(1, threat.Health - a.DefenseDamage);
                    threat.NeedsSave = true;
                    a.DefensesLeft--;
                    a.NextDefendTick = _tick + 100;
                    Notice(threat, $"{npc.DisplayName} lunges at you. Back away.");
                }
            }
            else if (ApproachTile(npc, threat) is { } goal) WalkAnimal(npc, goal);
            return true;
        }
        a.Activity = "fleeing";
        if (a.RetreatTarget is not { } escape || (npc.X, npc.Y) == escape)
        {
            if (!npc.Within(threat.X, threat.Y, 10)) return true;
            a.RetreatTarget = RoamOffsets.Select(v => (X: npc.X + v.X, Y: npc.Y + v.Y))
                .Where(v => World.Passable(v.X, v.Y, npc.Z))
                .OrderByDescending(v => Math.Abs(v.X - threat.X) + Math.Abs(v.Y - threat.Y))
                .Select(v => ((int X, int Y)?)v).FirstOrDefault();
        }
        if (a.RetreatTarget is { } goalAway && !WalkAnimal(npc, goalAway)) a.RetreatTarget = null;
        return true;
    }

    private bool StepCalledDog(Npc npc, AnimalState a)
    {
        if (a.CalledBy is null) return false;
        if (_tick >= a.CallUntil || !_peers.TryGetValue(a.CalledBy.Value, out var caller) || !caller.Playing ||
            !npc.Within(caller.X, caller.Y, DogCallRange + 8) || Math.Abs(npc.Z - caller.Z) > 1)
        { a.CalledBy = null; return false; }
        if (npc.Within(caller.X, caller.Y, 2) && AnimalWithinReach(npc, caller))
        { a.Activity = "beside the caller"; return true; }
        a.Activity = "coming to the whistle";
        if (ApproachTile(npc, caller) is { } goal) WalkAnimal(npc, goal);
        return true;
    }

    private bool IsAnimalWater(int x, int y, int z) => World.Passable(x, y, z) && World.IsWater(World.SurfaceAt(x, y, z));
    private bool IsGrazingGround(Npc n) => World.SurfaceAt(n.X, n.Y, n.Z) is "grass" or "lawn" or "shortgrass" or "leaves" or "thickforrest";

    private (int X, int Y)? FindAnimalWater(Npc n, Func<int, int, bool>? allow = null, bool constrainRoute = true)
    {
        // A water rectangle may be large. Probe a few nearby points, not
        // every tile, and only accept water that has a real navigable route.
        var candidates = new HashSet<(int X, int Y)>();
        foreach (WorldArea area in World.Areas.Where(a => a.Active && a.MinZ <= n.Z && a.MaxZ >= n.Z && World.IsWater(a.Surface)))
        {
            var sample = new HashSet<(int X, int Y)>();
            void Add(int x, int y)
            {
                if ((allow is null || allow(x, y)) && n.Within(x, y, WaterSearchRange) && IsAnimalWater(x, y, n.Z)) sample.Add((x, y));
            }
            int x = Math.Clamp(n.X, area.MinX, area.MaxX), y = Math.Clamp(n.Y, area.MinY, area.MaxY);
            for (int dx = -2; dx <= 2; dx++) for (int dy = -2; dy <= 2; dy++)
                Add(Math.Clamp(x + dx, area.MinX, area.MaxX), Math.Clamp(y + dy, area.MinY, area.MaxY));
            foreach (var close in sample.OrderBy(t => n.DistanceTo(t.X, t.Y)).Take(4)) candidates.Add(close);
            sample.Clear();
            Add((area.MinX + area.MaxX) / 2, (area.MinY + area.MaxY) / 2);
            Add(area.MinX, area.MinY); Add(area.MaxX, area.MinY); Add(area.MinX, area.MaxY); Add(area.MaxX, area.MaxY);
            candidates.UnionWith(sample);
        }
        foreach (var target in candidates.OrderBy(t => n.DistanceTo(t.X, t.Y)).Take(24))
        {
            var route = FindAnimalRoute(n, target);
            if (route.Count == 0 || (constrainRoute && allow is not null && route.Any(p => !allow(p.X, p.Y))) || !IsAnimalWater(route[^1].X, route[^1].Y, route[^1].Z)) continue;
            n.RouteTarget = target;
            n.WalkRoute.Clear();
            foreach (var step in route) n.WalkRoute.Enqueue(step);
            return target;
        }
        return null;
    }

    private bool AnimalFree(Npc n, (int X, int Y, int Z) pos) => !_peers.Values.Any(p => p.Playing && (p.X, p.Y, p.Z) == pos) &&
        !Npcs.All.Any(other => other != n && !other.CareHidden && (other.X, other.Y, other.Z) == pos);
    private List<(int X, int Y, int Z)> FindAnimalRoute(Npc n, (int X, int Y) goal) =>
        NpcRoutes.Find(World, (n.X, n.Y, n.Z), goal, pos => AnimalFree(n, pos));

    private IEnumerable<(int X, int Y)> ApproachTiles(Npc n, ConnectedPlayer p) => new[] { (p.X, p.Y + 1), (p.X, p.Y - 1), (p.X + 1, p.Y), (p.X - 1, p.Y) }
        .Where(v => World.Passable(v.Item1, v.Item2, p.Z) && AnimalFree(n, (v.Item1, v.Item2, p.Z)))
        .OrderBy(v => n.DistanceTo(v.Item1, v.Item2));

    private (int X, int Y)? ApproachTile(Npc n, ConnectedPlayer p) => ApproachTiles(n, p)
        .Select(v => ((int X, int Y)?)v).FirstOrDefault();

    private bool WalkAnimal(Npc npc, (int X, int Y) goal)
    {
        if ((npc.X, npc.Y) == goal) return false;
        if (npc.RouteTarget != goal) { npc.RouteTarget = goal; npc.WalkRoute.Clear(); npc.NextRouteSearch = 0; }
        if (npc.WalkRoute.Count == 0)
        {
            if (_tick < npc.NextRouteSearch) return false;
            npc.NextRouteSearch = _tick + 60;
            foreach (var step in FindAnimalRoute(npc, goal)) npc.WalkRoute.Enqueue(step);
        }
        if (!npc.WalkRoute.TryDequeue(out var next)) return false;
        int dx = next.X - npc.X, dy = next.Y - npc.Y;
        var move = World.TryMove(npc.X, npc.Y, npc.Z, dx, dy);
        if (!move.Moved || move.Z != next.Z || !AnimalFree(npc, next) || (dx != 0 && dy != 0 &&
            (!World.TryMove(npc.X, npc.Y, npc.Z, dx, 0).Moved || !World.TryMove(npc.X, npc.Y, npc.Z, 0, dy).Moved)))
        { npc.WalkRoute.Clear(); return false; }
        FinishNpcStep(npc, move);
        return true;
    }
}
