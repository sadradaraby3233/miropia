using System.Text.Json;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record PetConfig(string[] Adoptable, WorkPlace Home, StrollPoint[]? HomeTrail = null);
internal sealed record PetSave(string Id, double Hunger, double Thirst, int Health, double Energy = 90,
    double Cheer = 65, double Clean = 85, int Bond = 0, int Fetches = 0, int Food = 0, int Water = 0, bool FetchBall = false,
    bool Roaming = false, long NeedsAt = 0, int? RoamX = null, int? RoamY = null, int? RoamZ = null, int? AnchorX = null, int? AnchorY = null);

public sealed partial class GameServer
{
    private sealed class Pet(string owner, Npc npc, PetSave state)
    {
        public readonly string Owner = owner;
        public readonly Npc Npc = npc;
        public PetSave State = state;
        public string Order = state.Roaming ? "roam" : "home";
        public (int X, int Y, int Z)? RoamAnchor;
        public (int X, int Y)? Ball;
        public long NextCare, NextFetch, NextSave, FetchExpires;
    }

    private PetConfig? _petConfig;
    private readonly Dictionary<string, Pet> _pets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Pet> _petsByOwner = new(StringComparer.OrdinalIgnoreCase);

    private void LoadPets()
    {
        _petConfig = null; _pets.Clear(); _petsByOwner.Clear();
        string path = Path.Combine(_serverDir, "data", "pets.json");
        if (!File.Exists(path)) return;
        try
        {
            var config = JsonSerializer.Deserialize<PetConfig>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (config?.Adoptable is not { Length: >= 1 and <= 32 } || !ValidWorkPlace(config.Home)) { Log.Add("pets: invalid adoption config"); return; }
            _petConfig = config;
            foreach (var acc in Accounts.LoadPetAccounts())
            {
                var state = ReadPet(acc.PetData);
                if (state is null || !config.Adoptable.Contains(state.Id) || _pets.ContainsKey(state.Id) ||
                    Npcs.All.FirstOrDefault(n => n.Id == state.Id && n.Animal?.Species == AnimalSpecies.Dog) is not { } dog) continue;
                var pet = new Pet(acc.Name, dog, state);
                _pets.Add(dog.Id, pet); _petsByOwner.Add(acc.Name, pet);
                var a = dog.Animal!;
                a.Hunger = state.Hunger; a.Thirst = state.Thirst; a.Health = state.Health;
                if (state.NeedsAt > 0)
                {
                    long elapsed = Math.Clamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - state.NeedsAt, 0L, 3600L);
                    a.Hunger = Math.Min(100, a.Hunger + elapsed * 0.28); a.Thirst = Math.Min(100, a.Thirst + elapsed * 0.48);
                }
                if (a.Health == 0) a.RecoverAt = _tick + 35 * 60;
                foreach (var spot in PetHomeTiles(dog))
                {
                    (dog.X, dog.Y, dog.Z) = spot;
                    break;
                }
                if (state.Roaming && state.RoamX is int x && state.RoamY is int y && state.RoamZ is int z &&
                    World.Passable(x, y, z) && AnimalFree(dog, (x, y, z)))
                    (dog.X, dog.Y, dog.Z) = (x, y, z);
                if (state.Roaming) pet.RoamAnchor = (state.AnchorX ?? dog.X, state.AnchorY ?? dog.Y, dog.Z);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("pets: could not load pets.json: " + ex.Message); }
    }

    private static PetSave? ReadPet(string data)
    {
        if (data.Length == 0) return null;
        try
        {
            var state = JsonSerializer.Deserialize<PetSave>(Convert.FromBase64String(data));
            if (state is not null && WorkText(state.Id, 60) && state.Health is >= 0 and <= 100 && state.Bond is >= 0 and <= 100 &&
                state.Hunger is >= 0 and <= 100 && state.Thirst is >= 0 and <= 100 && state.Energy is >= 0 and <= 100 &&
                state.Cheer is >= 0 and <= 100 && state.Clean is >= 0 and <= 100 && state.Food is >= 0 and <= 4 &&
                state.Water is >= 0 and <= 4 && state.Fetches >= 0) return state;
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { }
        return null;
    }

    private string WritePet(ConnectedPlayer p)
    {
        if (!_petsByOwner.TryGetValue(p.Account.Name, out var pet)) return "";
        return WritePetState(pet);
    }

    private static string WritePetState(Pet pet)
    {
        var dog = pet.Npc; var a = dog.Animal!;
        pet.State = pet.State with { Hunger = a.Hunger, Thirst = a.Thirst, Health = a.Health,
            NeedsAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), RoamX = dog.X, RoamY = dog.Y, RoamZ = dog.Z, AnchorX = pet.RoamAnchor?.X, AnchorY = pet.RoamAnchor?.Y };
        return Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(pet.State));
    }

    private void CheckPetOnJoin(ConnectedPlayer p)
    {
        if (_petsByOwner.TryGetValue(p.Account.Name, out var pet) && pet.State.FetchBall && pet.Ball is null)
            ReturnFetchBall(pet, p, successful: false);
    }

    private void PetOnDisconnect(ConnectedPlayer p)
    {
        if (!_petsByOwner.TryGetValue(p.Account.Name, out var pet)) return;
        if (pet.State.FetchBall && !ReturnFetchBall(pet, p, successful: false)) pet.Ball = null;
        pet.Order = pet.State.Roaming ? "roam" : "home";
        pet.Npc.WalkRoute.Clear();
    }

    private IEnumerable<(int X, int Y, int Z)> PetHomeTiles(Npc dog)
    {
        if (_petConfig?.Home is not { } home) yield break;
        foreach (var (dx, dy) in new[] { (0, 0), (-1, 0), (1, 0), (0, 1), (0, -1), (-1, 1), (1, -1), (2, 0), (-2, 0) })
        {
            var spot = (home.X + dx, home.Y + dy, home.Z);
            if (World.Passable(spot.Item1, spot.Item2, spot.Item3) && AnimalFree(dog, spot)) yield return spot;
        }
    }

    private static string PetStatus(Pet pet) => $"{pet.Npc.DisplayName}. {pet.Npc.Animal!.Activity}. Hunger {(int)pet.Npc.Animal.Hunger}, thirst {(int)pet.Npc.Animal.Thirst}, energy {(int)pet.State.Energy}, happiness {(int)pet.State.Cheer}, cleanliness {(int)pet.State.Clean}, bond {pet.State.Bond}, health {pet.Npc.Animal.Health}, out of 100. Food dish {pet.State.Food} of 4. Water bowl {pet.State.Water} of 4. Fetches {pet.State.Fetches}.";

    private void AdoptDog(ConnectedPlayer p, Npc dog)
    {
        if (_petConfig?.Adoptable.Contains(dog.Id) != true || dog.Animal?.Species != AnimalSpecies.Dog)
        { Notice(p, "That animal is not available for adoption."); return; }
        if (_pets.ContainsKey(dog.Id) || _petsByOwner.ContainsKey(p.Account.Name))
        { Notice(p, "This dog already has an owner, or you already have an adopted dog."); return; }
        var a = dog.Animal;
        if (!CanHandlePet(p, dog) || a.AngryAt.HasValue || a.Health < 25) { Notice(p, "Get beside the dog on foot while it is calm."); return; }
        var pet = new Pet(p.Account.Name, dog, new(dog.Id, a.Hunger, a.Thirst, a.Health, Bond: 5)) { Order = "follow" };
        _pets.Add(dog.Id, pet); _petsByOwner.Add(p.Account.Name, pet);
        if (!Persist(p))
        { _pets.Remove(dog.Id); _petsByOwner.Remove(p.Account.Name); Notice(p, "The adoption could not be saved. No owner changed."); return; }
        a.CalledBy = null; dog.WalkRoute.Clear();
        Notice(p, $"You adopt {dog.DisplayName}. Your dog will follow you. Press Alt plus P to manage your pet, find the home bed, or give commands.");
    }

    private bool CanHandlePet(ConnectedPlayer p, Npc dog) => AnimalWithinReach(dog, p) && !p.Airborne && !p.Sitting &&
        p.RidingKind.Length == 0 && p.CarryingPatient.Length == 0 && p.DraggingId == 0 && p.BalanceDownUntil == 0 && p.BalanceUntil == 0;

    private void DoPet(ConnectedPlayer p, JsonElement packet)
    {
        string op = Str(packet, "op"), id = Str(packet, "id");
        if (op == "pet_find_adoptable") { if (!TryGuideAdoption(p, id)) Notice(p, "That dog is no longer available."); return; }
        if (op == "adopt" && Npcs.All.FirstOrDefault(n => n.Id == id && !n.CareHidden) is { } dog) { AdoptDog(p, dog); return; }
        if (!_petsByOwner.TryGetValue(p.Account.Name, out Pet? pet))
        {
            if (_petConfig is null) { Notice(p, "This world does not have pet adoption."); return; }
            if (op != "menu") { Notice(p, "You do not own a pet."); return; }
            var available = Npcs.All.Where(n => n.Animal?.Species == AnimalSpecies.Dog && _petConfig.Adoptable.Contains(n.Id) && !_pets.ContainsKey(n.Id))
                .Select(n => new WorkEntry($"Find {n.DisplayName}", "pet_find_adoptable", n.Id)).ToList();
            if (available.Count == 0) { Notice(p, "All dogs in the adoption program have a home right now."); return; }
            if (available.Count > 0) SendPetMenu(p, "Visit an adoptable dog, then use F7 to adopt it in person.", available);
            return;
        }
        Npc npc = pet.Npc;
        var a = npc.Animal!;
        if (op == "menu")
        {
            SendPetMenu(p, $"Your dog: {npc.DisplayName}. {a.Activity}.", [new("Check needs and bond", "status"), new("Find your dog", "guide"),
                new("Directions to the home bed and bowls", "home_guide"), new("Follow me", "follow"), new("Sit and stay here", "stay"),
                new("Go to the home bed", "home"), new("Let your dog roam nearby", "roam"), new("Pet and praise", "pet"), new("Brush your dog", "groom"),
                new("Play fetch with a ball", "fetch"), new("Offer food now", "feed_options"),
                new("Stock the home food dish", "food_bowl"), new("Fill the home water bowl", "water_bowl")]);
            return;
        }
        if (op == "status") { Notice(p, PetStatus(pet)); return; }
        if (op == "guide") { WorkGuide(p, new(npc.DisplayName, npc.X, npc.Y, npc.Z, "This points straight toward your dog, not around walls.")); return; }
        if (op == "home_guide" && _petConfig is { } cfg) { WorkGuide(p, cfg.Home); return; }
        if (op == "feed_options")
        {
            Send(p.PeerId, Packet(Protocol.AnimalSupply, ("id", npc.Id), ("name", npc.DisplayName), ("op", "feed"),
                ("entries", JsonSerializer.SerializeToElement(AvailableAnimalSupplies(p, a, false).Take(32).ToArray()))), Protocol.ChannelEvent);
            return;
        }
        if (op is "food_bowl" or "water_bowl") { FillPetBowl(p, pet, op == "water_bowl"); return; }
        if (op is "follow" or "home" or "stay" or "roam")
        {
            if (!CanHandlePet(p, npc)) { Notice(p, "Get beside your dog to give that command. A whistle can call your dog from farther away."); return; }
            if (pet.State.FetchBall && !ReturnFetchBall(pet, p, successful: false)) return;
            bool wasRoaming = pet.State.Roaming;
            var oldAnchor = pet.RoamAnchor;
            pet.State = pet.State with { Roaming = op == "roam" };
            pet.RoamAnchor = op == "roam" ? (npc.X, npc.Y, npc.Z) : null;
            if (wasRoaming != pet.State.Roaming && !Persist(p))
            { pet.State = pet.State with { Roaming = wasRoaming }; pet.RoamAnchor = oldAnchor; Notice(p, "That command could not be saved."); return; }
            pet.Order = op;
            a.Activity = op switch { "follow" => "following you", "stay" => "sitting and staying", "roam" => "roaming nearby", _ => "going home" };
            npc.WalkRoute.Clear();
            Notice(p, $"{npc.DisplayName} is {a.Activity}.");
            return;
        }
        if (!CanHandlePet(p, npc)) { Notice(p, "Stand beside your dog with nothing in the way."); return; }
        if (a.Health == 0) { Notice(p, "Give your dog a little time to recover."); return; }
        if (op == "fetch") { StartPetFetch(p, pet); return; }
        if (op is not ("pet" or "groom")) return;
        if (_tick < pet.NextCare) { Notice(p, "Give your dog a moment before trying again."); return; }
        if (op == "groom" && p.LeftHand != "pet_brush" && p.RightHand != "pet_brush" && p.Carrying.CountOf("pet_brush") == 0)
        { Notice(p, "You need a dog brush. Eastgate Market sells them."); return; }
        if (op == "groom" && pet.State.Clean >= 96) { Notice(p, "Your dog is already clean."); return; }
        var old = pet.State;
        pet.State = old with { Bond = Math.Min(100, old.Bond + 2), Cheer = Math.Min(100, old.Cheer + 12),
            Clean = op == "groom" ? Math.Min(100, old.Clean + 38) : old.Clean };
        if (!Persist(p)) { pet.State = old; Notice(p, "Pet care could not be saved. Try again."); return; }
        pet.NextCare = _tick + 420;
        Notice(p, op == "groom" ? $"You brush {npc.DisplayName}. The coat is cleaner." : $"{npc.DisplayName} leans into your hand and wags. Your bond grows.");
    }

    private void SendPetMenu(ConnectedPlayer p, string title, List<WorkEntry> entries) =>
        Send(p.PeerId, Packet(Protocol.PetMenu, ("title", title), ("entries", JsonSerializer.SerializeToElement(entries))), Protocol.ChannelEvent);

    private bool TryGuideAdoption(ConnectedPlayer p, string id)
    {
        if (_petConfig?.Adoptable.Contains(id) != true || _pets.ContainsKey(id) || Npcs.All.FirstOrDefault(n => n.Id == id) is not { } n) return false;
        WorkGuide(p, new(n.DisplayName, n.X, n.Y, n.Z, "Get beside the dog on foot, then open F7 and choose Adopt."));
        return true;
    }

    private void FillPetBowl(ConnectedPlayer p, Pet pet, bool water)
    {
        if (_petConfig is not { } cfg || !CanDoWork(p, cfg.Home)) return;
        var old = pet.State;
        if ((water ? old.Water : old.Food) >= 4) { Notice(p, "That bowl is already full."); return; }
        var supply = AvailableAnimalSupplies(p, pet.Npc.Animal!, water).FirstOrDefault(s => s.From == "bag");
        if (supply is null || !p.Carrying.Take(supply.Item)) { Notice(p, water ? "Put a water item in your bag to fill the bowl." : "Put suitable food in your bag to fill the dish."); return; }
        pet.State = water ? old with { Water = old.Water + 1 } : old with { Food = old.Food + 1 };
        if (!Persist(p)) { p.Carrying.Add(supply.Item); pet.State = old; Notice(p, "Stocking the bowl could not be saved. Nothing was spent."); return; }
        SendHands(p);
        Notice(p, $"You put {Items.DisplayOf(supply.Item)} in the home {(water ? "water bowl" : "food dish")}.");
    }

    private void StartPetFetch(ConnectedPlayer p, Pet pet)
    {
        if (pet.State.FetchBall || _tick < pet.NextFetch || pet.State.Energy < 24 || pet.Npc.Animal!.Thirst > 78)
        { Notice(p, "Your dog needs a break and enough water before playing fetch again."); return; }
        int heading = Movement.HeadingFrom(p.Facing, 1, 0);
        int dx = Movement.HeadingDx(heading), dy = Movement.HeadingDy(heading);
        var target = (p.X, p.Y);
        for (int i = 1; i <= 7; i++)
        {
            var next = (p.X + i * dx, p.Y + i * dy);
            if (!World.Passable(next.Item1, next.Item2, p.Z) || World.FloorUnder(next.Item1, next.Item2, p.Z) != p.Z ||
                World.IsWater(World.SurfaceAt(next.Item1, next.Item2, p.Z))) break;
            target = next;
        }
        if (target == (p.X, p.Y) || FindAnimalRoute(pet.Npc, target).Count == 0)
        { Notice(p, "Face some clear ground to roll the ball a short way."); return; }
        if (!p.Carrying.Take("ball")) { Notice(p, "Put a football in your bag to play fetch."); return; }
        var old = pet.State;
        pet.State = old with { FetchBall = true, Energy = Math.Max(0, old.Energy - 18) };
        if (!Persist(p)) { p.Carrying.Add("ball"); pet.State = old; Notice(p, "Fetch could not be saved. The ball is still in your bag."); return; }
        pet.Ball = target; pet.Order = "fetch"; pet.NextFetch = _tick + 360; pet.FetchExpires = _tick + 25 * 60;
        pet.Npc.WalkRoute.Clear();
        HeardAt("items/drop/ball", target.Item1, target.Item2, p.Z);
        SendHands(p);
        Notice(p, $"You roll the ball and {pet.Npc.DisplayName} chases it.");
    }

    private bool ReturnFetchBall(Pet pet, ConnectedPlayer owner, bool successful)
    {
        if (!pet.State.FetchBall) return true;
        var old = pet.State;
        pet.State = old with { FetchBall = false, Bond = Math.Min(100, old.Bond + (successful ? 4 : 0)),
            Cheer = Math.Min(100, old.Cheer + (successful ? 28 : 0)), Fetches = successful && old.Fetches < int.MaxValue ? old.Fetches + 1 : old.Fetches };
        owner.Carrying.Add("ball");
        if (!Persist(owner)) { owner.Carrying.Take("ball"); pet.State = old; return false; }
        pet.Ball = null;
        pet.Order = "follow";
        SendHands(owner);
        Notice(owner, successful ? $"{pet.Npc.DisplayName} brings your ball back. It is back in your bag." : "Your fetch ball is back in your bag.");
        return true;
    }

    private bool CallOwnDog(ConnectedPlayer p)
    {
        if (!FeatureOn("pets") || !_petsByOwner.TryGetValue(p.Account.Name, out var pet)) return false;
        Npc dog = pet.Npc;
        if (!dog.Within(p.X, p.Y, DogCallRange) || dog.Z != p.Z || dog.Animal!.Health == 0)
        { Notice(p, $"{dog.DisplayName} is too far away or unable to come. F9 tells you where to look."); return true; }
        if (pet.State.FetchBall && !ReturnFetchBall(pet, p, successful: false)) return true;
        pet.Order = "follow";
        if (pet.State.Roaming) { pet.State = pet.State with { Roaming = false }; p.NeedsSave = true; }
        dog.WalkRoute.Clear();
        dog.Animal.Activity = "coming to your whistle";
        Notice(p, $"{dog.DisplayName} heard your whistle and will come if there is an open route.");
        return true;
    }

    private bool StepPet(Npc dog, AnimalState a)
    {
        if (!_pets.TryGetValue(dog.Id, out Pet? pet) || _petConfig is not { } cfg) return false;
        var owner = AllPlayers().FirstOrDefault(p => p.Account.Name == pet.Owner);
        bool atHome = dog.Z == cfg.Home.Z && dog.Within(cfg.Home.X, cfg.Home.Y, 2);
        if (_tick >= a.NextNeedTick)
        {
            a.NextNeedTick = _tick + 60;
            if (a.Health == 0 && _tick >= a.RecoverAt) { a.Health = 35; a.Thirst = Math.Min(80, a.Thirst); a.Hunger = Math.Min(80, a.Hunger); }
            a.Hunger = Math.Min(100, a.Hunger + 0.28); a.Thirst = Math.Min(100, a.Thirst + (pet.Order == "fetch" ? 0.85 : 0.48));
            if (atHome && pet.State.Food > 0 && a.Hunger >= 56)
            { a.Hunger = Math.Max(0, a.Hunger - 42); pet.State = pet.State with { Food = pet.State.Food - 1 }; }
            if (atHome && pet.State.Water > 0 && a.Thirst >= 50)
            { a.Thirst = Math.Max(0, a.Thirst - 53); pet.State = pet.State with { Water = pet.State.Water - 1 }; }
            if ((a.Thirst > 94 || a.Hunger > 96) && a.Health > 20) a.Health--;
            else if (a.Health > 0 && a.Thirst < 70 && a.Hunger < 76) a.Health = Math.Min(100, a.Health + 1);
            pet.State = pet.State with { Energy = Math.Clamp(pet.State.Energy + (atHome || pet.Order == "stay" ? 1.65 : -0.24), 0, 100),
                Cheer = Math.Max(0, pet.State.Cheer - (a.Hunger > 70 || a.Thirst > 70 ? 0.58 : 0.12)),
                Clean = Math.Max(0, pet.State.Clean - (World.SurfaceAt(dog.X, dog.Y, dog.Z) == "mud" ? 0.85 : 0.16)) };
            if (_tick >= pet.NextSave)
            {
                pet.NextSave = _tick + 1800;
                if (owner is not null) owner.NeedsSave = true;
                else if (Accounts.Load(pet.Owner, out var account))
                { account.PetData = WritePetState(pet); if (!Accounts.Save(account)) Log.Add("pets: offline state could not be saved"); }
            }
        }
        if (a.Health == 0 || _tick < a.NextMoveTick) return true;
        a.NextMoveTick = _tick + a.WalkTicks;
        if (owner is null) pet.Order = pet.State.Roaming ? "roam" : "home";
        else if (pet.State.FetchBall && _tick >= pet.FetchExpires && (pet.Order is "fetch" or "return ball"))
        {
            if (!ReturnFetchBall(pet, owner, successful: false)) pet.FetchExpires = _tick + 120;
            return true;
        }
        if (pet.Order == "fetch" && pet.Ball is { } ball)
        {
            a.Activity = "chasing the ball";
            if ((dog.X, dog.Y) == ball) { pet.Order = "return ball"; dog.WalkRoute.Clear(); }
            else WalkAnimal(dog, ball);
            return true;
        }
        if (pet.Order != "return ball" && a.Thirst >= 24 && IsAnimalWater(dog.X, dog.Y, dog.Z))
        { a.Activity = "drinking at the water"; a.Thirst = Math.Max(0, a.Thirst - 47); return true; }
        if (pet.Order != "return ball" && a.Thirst >= 28 && TryPetOffer(pet, a)) return true;
        if (pet.Order == "roam") { StepRoamingPet(pet, a, owner); return true; }
        if (pet.Order is "follow" or "return ball" && owner is not null)
        {
            a.Activity = pet.Order == "return ball" ? "bringing back the ball" : "following you";
            if (pet.Order == "follow" && a.Thirst >= 28 && dog.Z == owner.Z && dog.Within(owner.X, owner.Y, 9) &&
                TryPetWater(dog, a, (x, y) => owner.Within(x, y, 4), constrainRoute: false)) return true;
            if (dog.Z == owner.Z && dog.Within(owner.X, owner.Y, 2) && AnimalWithinReach(dog, owner))
            {
                if (pet.Order == "return ball") ReturnFetchBall(pet, owner, successful: true);
                else a.Activity = "beside you";
            }
            else if (dog.Z == owner.Z && dog.Within(owner.X, owner.Y, 70) && ApproachTile(dog, owner) is { } target)
                WalkAnimal(dog, target);
            else a.Activity = "waiting for you to come closer";
            return true;
        }
        if (pet.Order == "stay") { a.Activity = "sitting and staying"; return true; }
        if (atHome) { a.Activity = "resting by the home bed"; return true; }
        a.Activity = "walking home";
        var destination = PetHomeTiles(dog).Select(p => ((int X, int Y, int Z)?)p).FirstOrDefault();
        if (destination is { } home)
        {
            var partial = cfg.HomeTrail?.Where(w => w is not null && dog.Within(w.X, w.Y, 48) && !dog.Within(w.X, w.Y, 1) &&
                    OpenWorld.Engine.World.WorldMath.DistanceBetween(w.X, w.Y, home.X, home.Y) + 8 < dog.DistanceTo(home.X, home.Y))
                .OrderBy(w => OpenWorld.Engine.World.WorldMath.DistanceBetween(w.X, w.Y, home.X, home.Y)).FirstOrDefault();
            WalkAnimal(dog, partial is not null && !dog.Within(home.X, home.Y, 36) ? (partial.X, partial.Y) : (home.X, home.Y));
        }
        return true;
    }

    private bool TryPetOffer(Pet pet, AnimalState a)
    {
        var dog = pet.Npc;
        var item = Items.Loose.Where(i => i.WaterServings > 0 && i.Z == dog.Z && i.OfferedBy == pet.Owner && dog.Within(i.X, i.Y, 15))
            .OrderBy(i => dog.DistanceTo(i.X, i.Y)).FirstOrDefault();
        if (item is null) return false;
        if (dog.Within(item.X, item.Y, 1) && World.BlockageBetween(dog.X, dog.Y, dog.Z, item.X, item.Y, item.Z) < 0.001)
        {
            item.WaterServings = 0;
            a.Thirst = Math.Max(0, a.Thirst - (item.ItemKind == "mug" ? 35 : 64));
            if (item.ItemKind == "water_bottle")
            {
                Items.Remove(item); Items.Place("opened_water_bottle", item.X, item.Y, item.Z);
            }
            dog.WalkRoute.Clear(); a.Activity = "drinking from the water you set down";
            return true;
        }
        var goals = new[] { (item.X, item.Y), (item.X + 1, item.Y), (item.X - 1, item.Y), (item.X, item.Y + 1), (item.X, item.Y - 1) };
        foreach (var target in goals.Where(t => World.Passable(t.Item1, t.Item2, dog.Z) && AnimalFree(dog, (t.Item1, t.Item2, dog.Z)))
            .OrderBy(t => dog.DistanceTo(t.Item1, t.Item2)).Take(3))
        {
            if (World.BlockageBetween(target.Item1, target.Item2, dog.Z, item.X, item.Y, item.Z) >= 0.001) continue;
            if (WalkAnimal(dog, target)) { a.Activity = "walking to the water you set down"; return true; }
        }
        return false;
    }

    private bool TryPetWater(Npc dog, AnimalState a, Func<int, int, bool> near, bool constrainRoute = true)
    {
        if (a.WaterTarget is { } stale && (!near(stale.X, stale.Y) || !IsAnimalWater(stale.X, stale.Y, dog.Z))) a.WaterTarget = null;
        if (!a.WaterTarget.HasValue && _tick >= a.NextWaterSearch)
        { a.WaterTarget = FindAnimalWater(dog, near, constrainRoute); a.NextWaterSearch = _tick + 180; }
        if (a.WaterTarget is not { } source) return false;
        if (WalkAnimal(dog, source)) { a.Activity = "walking to water"; return true; }
        if (_tick >= a.NextWaterSearch) a.WaterTarget = null;
        return false;
    }

    private void StepRoamingPet(Pet pet, AnimalState a, ConnectedPlayer? owner)
    {
        var dog = pet.Npc;
        var anchor = pet.RoamAnchor ?? (dog.X, dog.Y, dog.Z);
        if (owner is not null && owner.Z == dog.Z && dog.Within(owner.X, owner.Y, 72))
        {
            anchor = (owner.X, owner.Y, owner.Z);
            pet.RoamAnchor = anchor;
            if (!dog.Within(owner.X, owner.Y, 40) && ApproachTile(dog, owner) is { } closer && WalkAnimal(dog, closer))
            { a.Activity = "catching up with you"; return; }
        }
        bool Near(int x, int y) => OpenWorld.Engine.World.WorldMath.DistanceBetween(anchor.X, anchor.Y, x, y) <= 34;
        if (a.Thirst >= SeekWater && TryPetWater(dog, a, Near)) return;
        if (a.Hunger >= 75 && Npcs.All.FirstOrDefault(n => n.Id == "baker_nilo" && !n.CareHidden && n.Z == dog.Z && Near(n.X, n.Y)) is { } baker)
        {
            if (dog.Within(baker.X, baker.Y, 2) && World.BlockageBetween(dog.X, dog.Y, dog.Z, baker.X, baker.Y, baker.Z) < 0.001)
            { a.Hunger = Math.Max(0, a.Hunger - 43); a.Activity = "eating food Nilo the baker shared"; return; }
            var stops = new[] { (baker.X + 1, baker.Y), (baker.X - 1, baker.Y), (baker.X, baker.Y + 1), (baker.X, baker.Y - 1) };
            foreach (var stop in stops.Where(t => Near(t.Item1, t.Item2) && World.Passable(t.Item1, t.Item2, dog.Z))
                .OrderBy(t => dog.DistanceTo(t.Item1, t.Item2)).Take(2))
                if (WalkAnimal(dog, stop)) { a.Activity = "walking to the baker"; return; }
        }
        a.Activity = "roaming nearby";
        var offset = RoamOffsets[a.PatrolIndex % RoamOffsets.Length];
        if (!WalkAnimal(dog, (anchor.X + offset.X * 2, anchor.Y + offset.Y * 2))) a.PatrolIndex = (a.PatrolIndex + 1) % RoamOffsets.Length;
    }

}
