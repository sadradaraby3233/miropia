using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenWorld.Engine.Security;
using OpenWorld.Engine.Storage;
using OpenWorld.Engine.World;

namespace OpenWorld.Server;

/// <summary>A counted bag: forty pieces of dirt is a number, not forty
/// things to read out. Serialised "item,count;..." — the shape the wire
/// and the account file already use.</summary>
public sealed class Inventory
{
    private readonly List<string> _names = new();
    private readonly List<int> _counts = new();

    public int Kinds => _names.Count;
    public int Total => _counts.Sum();
    public IReadOnlyList<string> Names => _names;
    public void Clear() { _names.Clear(); _counts.Clear(); }

    public int CountOf(string item)
    {
        int i = _names.IndexOf(item.ToLowerInvariant());
        return i < 0 ? 0 : _counts[i];
    }

    public void Add(string item, int howMany = 1)
    {
        if (howMany <= 0) return;
        string key = item.ToLowerInvariant();
        int i = _names.IndexOf(key);
        if (i < 0) { _names.Add(key); _counts.Add(howMany); }
        else _counts[i] += howMany;
    }

    public bool Take(string item, int howMany = 1)
    {
        string key = item.ToLowerInvariant();
        int i = _names.IndexOf(key);
        if (i < 0 || _counts[i] < howMany) return false;
        _counts[i] -= howMany;
        if (_counts[i] <= 0) { _names.RemoveAt(i); _counts.RemoveAt(i); }
        return true;
    }

    public string Serialise() => string.Join(";", _names.Select((n, i) => $"{n},{_counts[i]}"));

    public void Deserialise(string blob)
    {
        Clear();
        if (string.IsNullOrEmpty(blob)) return;
        foreach (string entry in blob.Split(';'))
        {
            string[] f = entry.Split(',');
            if (f.Length < 2) continue;
            if (int.TryParse(f[1], out int n) && n > 0) { _names.Add(f[0]); _counts.Add(n); }
        }
    }

    public string Describe(ItemCatalogue? catalogue = null)
    {
        if (_names.Count == 0) return "You are carrying nothing.";
        var parts = _names.Select((n, i) => $"{_counts[i]} {catalogue?.DisplayOf(n) ?? n}");
        return "You are carrying " + string.Join(", ", parts) + ".";
    }
}

/// <summary>What an item file said a thing is. Data, one JSON file per
/// kind, loaded forgivingly: a broken file is reported by name and
/// skipped, and the rest of the world still loads.</summary>
public sealed class ItemKind
{
    public required string Kind;
    public string DisplayName = "";
    public string Description = "";
    public string ItemClass = "";
    public double Weight;
    public HashSet<string> Flags = new(StringComparer.OrdinalIgnoreCase);
    public double SizeAcross, SizeHeight;
    public string SizeMaterial = "";
    public string UseDoes = "", UseConsumes = "";
    public int UseAmount = 1;
    public double HungerRestore, ThirstRestore;
    public string CookInto = "", BurnInto = "";
    public string CrushesInto = "", BreakSound = "";
    public int CrushTicks;
    public int CookTicks, BurnTicks, FuelSeconds;
    public bool Lights;
    public bool Has(string flag) => Flags.Contains(flag) || (flag == "containing" && ItemClass == "container");
}

public sealed class LooseItem : Entity
{
    public ulong Id;
    public required string ItemKind;
    public long UnderfootTicks, LastUnderfootTick;
    internal int WaterServings;
    internal string OfferedBy = "", WaterKind = "";
    public WorldArea? SolidArea;
}

public sealed class ItemCatalogue
{
    private readonly Dictionary<string, ItemKind> _kinds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<LooseItem> _loose = new();
    private readonly World _world;
    private ulong _nextId = 1;

    public ItemCatalogue(World world) => _world = world;
    public IReadOnlyList<LooseItem> Loose => _loose;
    public List<string> Problems { get; } = new();

    /// <summary>Load (or reload) one item file — the builder's path, so
    /// a thing built in-game exists in-game immediately.</summary>
    public bool LoadFile(string file)
    {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                JsonElement root = doc.RootElement;
                string kind = GetString(root, "name", Path.GetFileNameWithoutExtension(file)).ToLowerInvariant();
                var item = new ItemKind { Kind = kind, DisplayName = GetString(root, "display", kind), Description = GetString(root, "description"),
                    ItemClass = GetString(root, "class"), Weight = GetDouble(root, "weight") };
                if (root.TryGetProperty("flags", out JsonElement flags))
                    foreach (JsonElement f in flags.EnumerateArray()) if (f.ValueKind == JsonValueKind.String) item.Flags.Add(f.GetString()!);
                if (root.TryGetProperty("size", out JsonElement size))
                {
                    item.SizeAcross = GetDouble(size, "across"); item.SizeHeight = GetDouble(size, "height");
                    item.SizeMaterial = GetString(size, "material");
                }
                if (root.TryGetProperty("use", out JsonElement use))
                {
                    item.UseDoes = GetString(use, "does"); item.UseConsumes = GetString(use, "consumes");
                    item.UseAmount = (int)GetDouble(use, "amount", 1);
                    item.HungerRestore = GetDouble(use, "hunger_restore");
                    item.ThirstRestore = GetDouble(use, "thirst_restore");
                }
                if (root.TryGetProperty("cooks", out JsonElement cooks))
                {
                    item.CookInto = GetString(cooks, "into"); item.BurnInto = GetString(cooks, "burns_into");
                    item.CookTicks = (int)GetDouble(cooks, "cook_ticks", 300);
                    item.BurnTicks = (int)GetDouble(cooks, "burn_ticks", 300);
                }
                if (root.TryGetProperty("crushes", out JsonElement crushes))
                {
                    item.CrushesInto = GetString(crushes, "into");
                    item.CrushTicks = (int)GetDouble(crushes, "ticks", 45);
                    item.BreakSound = GetString(crushes, "sound");
                }
                if (root.TryGetProperty("lights", out _)) item.Lights = true;
                if (root.TryGetProperty("burns", out JsonElement burns) && burns.ValueKind == JsonValueKind.Object &&
                    burns.TryGetProperty("for", out JsonElement fuel) && fuel.ValueKind == JsonValueKind.Number &&
                    fuel.TryGetInt32(out int seconds) && seconds > 0)
                    item.FuelSeconds = seconds;
                _kinds[kind] = item;
                return true;
            }
            catch (Exception ex) { Problems.Add($"{Path.GetFileName(file)}: {ex.Message}"); return false; }
    }

    public int LoadDirectory(string dir)
    {
        int loaded = 0;
        if (!Directory.Exists(dir)) { Problems.Add("items directory not found: " + dir); return 0; }
        foreach (string file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            if (LoadFile(file)) loaded++;
        return loaded;
    }

    private static string GetString(JsonElement e, string name, string fallback = "") =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
    private static double GetDouble(JsonElement e, string name, double fallback = 0) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public ItemKind? KindOf(string kind) => _kinds.TryGetValue(kind, out ItemKind? k) ? k : null;

    /// <summary>The recipe whose cooked result is this kind — how a
    /// cooked thing knows what it burns into.</summary>
    public ItemKind? RecipeForCooked(string cooked) =>
        _kinds.Values.FirstOrDefault(k => k.CookInto == cooked.ToLowerInvariant() && k.BurnInto.Length > 0);
    public string DisplayOf(string kind) => KindOf(kind)?.DisplayName ?? kind.Replace('_', ' ');

    /// <summary>Put a thing on the ground. A kind tall enough that your
    /// foot cannot land on it is solid, framed into the world exactly the
    /// way a door is — there is no list anywhere of which items are solid.</summary>
    public LooseItem Place(string kind, int x, int y, int z)
    {
        var item = new LooseItem { Id = _nextId++, ItemKind = kind.ToLowerInvariant(), Kind = "item",
            DisplayName = DisplayOf(kind), X = x, Y = y, Z = z };
        ItemKind? def = KindOf(kind);
        if (def is not null && def.SizeHeight >= 2.0)
            item.SolidArea = _world.AddItemSolid(item.DisplayName, def.SizeMaterial.Length > 0 ? def.SizeMaterial : "standard", x, y, z);
        _loose.Add(item);
        return item;
    }

    public bool Remove(LooseItem item)
    {
        if (item.SolidArea is not null) item.SolidArea.Active = false; // toggling Active touches the world version
        return _loose.Remove(item);
    }

    public LooseItem? AtTile(int x, int y, int z) => _loose.FirstOrDefault(i => i.Z == z && i.AtTile(x, y));
    public bool HasAtTile(string kind, int x, int y, int z) =>
        _loose.Any(i => i.ItemKind == kind && i.Z == z && i.AtTile(x, y));
    public LooseItem? ById(ulong id) => _loose.FirstOrDefault(i => i.Id == id);
    public LooseItem? NearestWithin(int x, int y, int z, int range) =>
        _loose.Where(i => i.Within(x, y, range) && Math.Abs(i.Z - z) <= range)
            .OrderBy(i => Math.Max(i.DistanceTo(x, y), Math.Abs(i.Z - z))).ThenBy(i => Math.Abs(i.Z - z)).FirstOrDefault();
}

/// <summary>Name validation: a player name becomes a filename, so this is
/// the single place allowed to turn one into a path, and it validates
/// rather than escapes. Lowercase, so Kitsune and kitsune are one account
/// on every filesystem.</summary>
public static class PlayerName
{
    public const int Min = 3, Max = 20;
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul",
        "com0","com1","com2","com3","com4","com5","com6","com7","com8","com9",
        "lpt0","lpt1","lpt2","lpt3","lpt4","lpt5","lpt6","lpt7","lpt8","lpt9"
    };
    public static string Normalise(string raw) => raw.ToLowerInvariant();
    public static bool Valid(string raw)
    {
        string name = Normalise(raw);
        if (name.Length < Min || name.Length > Max) return false;
        if (Reserved.Contains(name)) return false;
        return name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');
    }
}

public sealed class StoredAccount
{
    public string Name = "", DisplayName = "", Email = "", Salt = "", PasswordHash = "";
    public int BirthYear, BirthMonth, BirthDay;
    public string Rank = "normal";
    public int X = 2, Y = 1, Z = 0;
    public double Facing;
    public string Inventory = "", Job = "";
    public int Money = 20, Health = 1000, BoneTicks;
    public string BlockedList = "", MutedList = "", NpcMemories = "", HeldItems = "", NpcCareData = "", LandmarkData = "", WorkData = "", PetData = "", ActivityData = "";
    public double Thirst, Hunger, Dirtiness, Wetness;
    public bool IsAdmin => StaffRanks.IsOperator(Rank);

    private static string Field(string v) => v.Length == 0 ? "-" : v;
    private static string Unfield(string v) => v == "-" ? "" : v;

    public string Serialise() => string.Join("|", new[]
    {
        DisplayName, Email, Salt, PasswordHash,
        BirthYear.ToString(), BirthMonth.ToString(), BirthDay.ToString(), Rank,
        X.ToString(), Y.ToString(), Z.ToString(), Facing.ToString(CultureInfo.InvariantCulture),
        Field(Inventory), Money.ToString(), Field(Job), Health.ToString(), BoneTicks.ToString(),
        Thirst.ToString(CultureInfo.InvariantCulture), Hunger.ToString(CultureInfo.InvariantCulture),
        Dirtiness.ToString(CultureInfo.InvariantCulture), Wetness.ToString(CultureInfo.InvariantCulture),
        Field(BlockedList), Field(MutedList), Field(NpcMemories), Field(HeldItems), Field(NpcCareData), Field(LandmarkData), Field(WorkData), Field(PetData), Field(ActivityData)
    });

    public bool Deserialise(string blob)
    {
        string[] p = blob.Split('|');
        if (p.Length < 12) return false;
        DisplayName = p[0]; Name = DisplayName.ToLowerInvariant();
        Email = p[1]; Salt = p[2]; PasswordHash = p[3];
        BirthYear = ParseInt(p[4]); BirthMonth = ParseInt(p[5]); BirthDay = ParseInt(p[6]);
        Rank = p[7];
        X = ParseInt(p[8]); Y = ParseInt(p[9]); Z = ParseInt(p[10]);
        Facing = ParseDouble(p[11]);
        if (p.Length > 12) Inventory = Unfield(p[12]);
        if (p.Length > 13) Money = ParseInt(p[13], 20);
        if (p.Length > 14) Job = Unfield(p[14]);
        if (p.Length > 15) Health = ParseInt(p[15], 1000);
        if (p.Length > 16) BoneTicks = ParseInt(p[16]);
        if (p.Length > 17) Thirst = ParseDouble(p[17]);
        if (p.Length > 18) Hunger = ParseDouble(p[18]);
        if (p.Length > 19) Dirtiness = ParseDouble(p[19]);
        if (p.Length > 20) Wetness = ParseDouble(p[20]);
        if (p.Length > 21) BlockedList = Unfield(p[21]);
        if (p.Length > 22) MutedList = Unfield(p[22]);
        NpcMemories = p.Length > 23 ? Unfield(p[23]) : "";
        HeldItems = p.Length > 24 ? Unfield(p[24]) : "";
        NpcCareData = p.Length > 25 ? Unfield(p[25]) : "";
        LandmarkData = p.Length > 26 ? Unfield(p[26]) : "";
        WorkData = p.Length > 27 ? Unfield(p[27]) : "";
        PetData = p.Length > 28 ? Unfield(p[28]) : "";
        ActivityData = p.Length > 29 ? Unfield(p[29]) : "";
        return true;
    }

    private static int ParseInt(string s, int fallback = 0) => int.TryParse(s, out int v) ? v : fallback;
    private static double ParseDouble(string s) => double.TryParse(s, CultureInfo.InvariantCulture, out double v) ? v : 0;
}

/// <summary>Accounts, owned by the server, one encrypted file per player,
/// written atomically (stage, then rename — a crash mid-save leaves a
/// whole account under one name or the other, never half of one).
/// The password never crosses the wire: registration sends a salt and a
/// hash, sign-in is challenge-response against sha256(hash|nonce), and an
/// unknown name gets a stable derived salt so challenges cannot be used
/// to enumerate who plays here. Storage encryption is the Phase 1
/// AES-256-GCM SecureStore, not the old obfuscation stack.</summary>
public sealed class AccountRegistry
{
    private string _legacyPassphrase = "";
    private IRecordProtection _records = new PassphraseRecordProtection("");
    private string _dir = "players/";

    public void Init(string encryptionKey, string playersDir) =>
        Init(new PassphraseRecordProtection(encryptionKey), playersDir, encryptionKey);

    public void Init(IRecordProtection records, string playersDir, string legacyPassphrase = "")
    {
        _records = records;
        _legacyPassphrase = legacyPassphrase;
        _dir = playersDir.EndsWith('/') || playersDir.EndsWith('\\') ? playersDir : playersDir + "/";
        Directory.CreateDirectory(_dir);
    }

    public string? PathFor(string name) => PlayerName.Valid(name) ? _dir + PlayerName.Normalise(name) + ".plinfo" : null;
    public bool Exists(string name) => PathFor(name) is { } p && (File.Exists(p) || File.Exists(p + ".tmp"));

    public bool Load(string name, out StoredAccount account)
    {
        account = new StoredAccount();
        if (PathFor(name) is not { } path) return false;
        // Older builds used one fixed .tmp name. Prefer the installed save;
        // a partial old stage must never overwrite good player data.
        if (ReadRecord(path, out account, out bool legacy))
        {
            if (legacy) Save(account);
            return true;
        }
        if (!ReadRecord(path + ".tmp", out account, out _)) return false;
        Save(account); // install a validated recovery; keep the old stage as a fallback
        return true;
    }

    private bool ReadRecord(string path, out StoredAccount account, out bool legacy)
    {
        account = new StoredAccount();
        legacy = false;
        try
        {
            if (!File.Exists(path)) return false;
            string stored = File.ReadAllText(path);
            string plain = _records.Decode(stored);
            if (plain.Length == 0 && _legacyPassphrase.Length > 0)
            {
                plain = LegacySecureStore.Decode(stored, _legacyPassphrase);
                legacy = plain.Length > 0;
            }
            return plain.Length > 0 && account.Deserialise(plain);
        }
        catch (Exception) { return false; }
    }

    public bool Save(StoredAccount account)
    {
        if (PathFor(account.Name) is not { } path) return false;
        string blob = _records.Encode(account.Serialise());
        if (blob.Length == 0) return false;
        // Register which saves need care recovery before committing the
        // encrypted account. A stale empty marker is harmless on restart.
        string marker = path + ".npc-care";
        if (account.NpcCareData.Length > 0 && !File.Exists(marker) && !AtomicTextFile.TryWrite(marker, "pending")) return false;
        string petMarker = path + ".pet-owner";
        if (account.PetData.Length > 0 && !File.Exists(petMarker) && !AtomicTextFile.TryWrite(petMarker, "adopted")) return false;
        if (!AtomicTextFile.TryWrite(path, blob)) return false;
        if (account.NpcCareData.Length == 0)
            try { File.Delete(marker); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return true;
    }

    internal IEnumerable<StoredAccount> LoadPetAccounts()
    {
        foreach (string marker in Directory.EnumerateFiles(_dir, "*.plinfo.pet-owner").Order(StringComparer.Ordinal))
        {
            string record = marker[..^".pet-owner".Length];
            if ((ReadRecord(record, out var account, out _) || ReadRecord(record + ".tmp", out account, out _)) &&
                account.PetData.Length > 0) yield return account;
        }
    }

    internal IEnumerable<StoredAccount> LoadCareAccounts()
    {
        foreach (string marker in Directory.EnumerateFiles(_dir, "*.plinfo.npc-care").Order(StringComparer.Ordinal))
        {
            string record = marker[..^".npc-care".Length];
            if ((ReadRecord(record, out var account, out _) || ReadRecord(record + ".tmp", out account, out _)) &&
                account.NpcCareData.Length > 0) yield return account;
        }
    }

    public (bool Ok, string Problem) Register(string name, string email, string salt, string hash,
                                              int by, int bm, int bd, out StoredAccount created)
    {
        created = new StoredAccount();
        if (!PlayerName.Valid(name)) return (false, "That name cannot be used.");
        if (Exists(name)) return (false, "That name is already taken.");
        if (!email.Contains('@') || !email.Contains('.')) return (false, "That email does not look right.");
        if (salt.Length == 0 || hash.Length == 0) return (false, "The password was not set correctly.");
        if (!DateTime.TryParse($"{by}-{bm}-{bd}", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime birth))
            return (false, "That birthday is not a real date.");
        if (birth > DateTime.Today.AddYears(-13)) return (false, "You must be at least 13 to play.");

        created = new StoredAccount
        {
            DisplayName = name, Name = PlayerName.Normalise(name), Email = email, Salt = salt,
            PasswordHash = hash, BirthYear = by, BirthMonth = bm, BirthDay = bd
        };
        return Save(created) ? (true, "") : (false, "The account could not be saved.");
    }

    public static string Sha256Hex(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    public string ChallengeSalt(string name) =>
        Load(name, out StoredAccount acc) ? acc.Salt : Sha256Hex(PlayerName.Normalise(name) + "|no-such-account");

    public static string ExpectedProof(string storedHash, string nonce) => Sha256Hex(storedHash + "|" + nonce);

    public bool Verify(string name, string nonce, string proof, out StoredAccount account)
    {
        account = new StoredAccount();
        if (proof.Length == 0 || !Load(name, out account)) return false;
        // Fixed-time comparison: proof checking must not leak how much of
        // the guess was right through timing.
        byte[] want = Encoding.UTF8.GetBytes(ExpectedProof(account.PasswordHash, nonce));
        byte[] got = Encoding.UTF8.GetBytes(proof.ToLowerInvariant());
        return want.Length == got.Length && CryptographicOperations.FixedTimeEquals(want, got);
    }
}

public readonly record struct TradingHours(int Opens, int Closes)
{
    public bool IsOpen(int hour) => Opens < Closes
        ? hour >= Opens && hour < Closes
        : hour >= Opens || hour < Closes;
}

/// <summary>A person with a routine: schedule stops by hour, sayings by
/// topic, prices. Data-driven from one JSON file each; an NPC with one
/// sound and one behaviour is not a character.</summary>
public sealed class Npc : Entity
{
    public required string Id;
    private bool _careHidden;
    internal bool SystemHidden;
    internal bool CareHidden { get => _careHidden || SystemHidden; set => _careHidden = value; }
    public AnimalState? Animal { get; init; }
    internal Queue<(int X, int Y, int Z)> WalkRoute { get; } = new();
    internal (int X, int Y)? RouteTarget;
    internal long NextRouteSearch;
    public List<(int Hour, int X, int Y)> Schedule = new();
    public Dictionary<string, string> Says = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> Buys = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> Sells = new(StringComparer.OrdinalIgnoreCase);
    public TradingHours? ShopHours { get; set; }
    public string JobResource = "";
    public int JobCount, JobPay;
    public string JobPitch = "";

    public (int X, int Y) TargetForHour(int hour)
    {
        if (Schedule.Count == 0) return (X, Y);
        var best = Schedule[^1];
        int selectedHour = -1;
        foreach (var stop in Schedule)
        {
            if (stop.Hour <= hour && stop.Hour >= selectedHour)
            {
                best = stop;
                selectedHour = stop.Hour;
            }
            else if (selectedHour < 0 && stop.Hour >= best.Hour) best = stop;
        }
        return (best.X, best.Y);
    }

    public string Say(string topic) =>
        Says.TryGetValue(topic, out string? line) ? line : Says.TryGetValue("default", out string? d) ? d : "...";

    public string LineFor(string topic, string fallback) =>
        Says.TryGetValue(topic, out string? line) ? line : fallback;
}

public sealed class NpcRegistry
{
    private readonly List<Npc> _npcs = new();
    public IReadOnlyList<Npc> All => _npcs;
    public List<string> Problems { get; } = new();

    public bool LoadFile(string file)
    {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                JsonElement root = doc.RootElement;
                int x = 0, y = 0, z = 0;
                if (root.TryGetProperty("at", out JsonElement at)) { x = (int)Num(at, "x"); y = (int)Num(at, "y"); z = (int)Num(at, "z"); }
                AnimalState? animal = null;
                if (root.TryGetProperty("animal", out JsonElement definition))
                {
                    if (!Enum.TryParse(Str(definition, "species"), true, out AnimalSpecies species) || !Enum.IsDefined(species))
                        throw new FormatException("animal.species must name a dog, deer, rabbit or boar.");
                    animal = new AnimalState(species, x, y, Num(definition, "hunger"), Num(definition, "thirst"));
                }
                var npc = new Npc
                {
                    Id = Str(root, "id", Path.GetFileNameWithoutExtension(file)),
                    Kind = animal is null ? "npc" : "animal", Animal = animal, X = x, Y = y, Z = z, DisplayName = Str(root, "name", Path.GetFileNameWithoutExtension(file)),
                    ShopHours = ReadShopHours(root)
                };
                if (root.TryGetProperty("goes", out JsonElement goes))
                    foreach (JsonElement stop in goes.EnumerateArray())
                        npc.Schedule.Add(((int)Num(stop, "hour"), (int)Num(stop, "x"), (int)Num(stop, "y")));
                if (root.TryGetProperty("says", out JsonElement says))
                    foreach (JsonProperty s in says.EnumerateObject()) npc.Says[s.Name] = s.Value.GetString() ?? "";
                if (root.TryGetProperty("sells", out JsonElement sells))
                    foreach (JsonProperty b in sells.EnumerateObject()) npc.Sells[b.Name] = b.Value.GetInt32();
                if (root.TryGetProperty("buys", out JsonElement buys))
                    foreach (JsonProperty b in buys.EnumerateObject()) npc.Buys[b.Name] = b.Value.GetInt32();
                if (root.TryGetProperty("job", out JsonElement job))
                {
                    npc.JobResource = Str(job, "resource"); npc.JobCount = (int)Num(job, "count");
                    npc.JobPay = (int)Num(job, "pay"); npc.JobPitch = Str(job, "pitch");
                }
                _npcs.RemoveAll(n => n.Id == npc.Id);
                _npcs.Add(npc);
                return true;
            }
            catch (Exception ex) { Problems.Add($"{Path.GetFileName(file)}: {ex.Message}"); return false; }
    }

    public int LoadDirectory(string dir)
    {
        int loaded = 0;
        if (!Directory.Exists(dir)) { Problems.Add("npcs directory not found: " + dir); return 0; }
        foreach (string file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            if (LoadFile(file)) loaded++;
        return loaded;
    }

    private static string Str(JsonElement e, string name, string fallback = "") =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    private static TradingHours? ReadShopHours(JsonElement root)
    {
        if (!root.TryGetProperty("shopHours", out JsonElement hours)) return null;
        if (hours.ValueKind != JsonValueKind.Object ||
            !hours.TryGetProperty("opens", out var opensValue) || opensValue.ValueKind != JsonValueKind.Number ||
            !hours.TryGetProperty("closes", out var closesValue) || closesValue.ValueKind != JsonValueKind.Number ||
            !opensValue.TryGetInt32(out int opens) || !closesValue.TryGetInt32(out int closes) ||
            opens is < 0 or > 23 || closes is < 0 or > 23 || opens == closes)
            throw new FormatException("shopHours needs different whole-hour opens and closes values between 0 and 23.");
        return new TradingHours(opens, closes);
    }

    public Npc? NearestWithin(int x, int y, int range) =>
        _npcs.Where(n => !n.CareHidden && n.Animal is null && n.Within(x, y, range)).OrderBy(n => n.DistanceTo(x, y)).FirstOrDefault();
}
