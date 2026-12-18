using OpenWorld.Engine.Security;
using System.Text.Json;
using OpenWorld.Engine.Audio;
using OpenWorld.Shared;

namespace OpenWorld.Server;

public enum PeerState { New, Challenged, Playing }

/// <summary>One connected player. Presentation state lives on the client;
/// everything here is server truth: position, hands, money, health.</summary>
public sealed class ConnectedPlayer : OpenWorld.Engine.World.Entity
{
    public ulong PeerId;
    public long ConnectedTick;
    internal bool IsLocalConnection { get; init; }
    public PeerState State = PeerState.New;
    public string PendingName = "";
    public string Nonce = "";
    public StoredAccount Account = new();
    public bool DevAdmin;
    public string Rank => Account.Rank;
    public double FacingDouble;
    public int Facing => (int)Math.Round(FacingDouble);
    public Inventory Carrying = new();
    internal NpcMemories NpcMemories { get; } = new();
    public int Money = 20;
    public int Health = 1000;
    public double Thirst, Hunger, Dirtiness, Wetness;
    public int[] CookTicksHeld = new int[2];
    public string RidingKind = "";
    public double RideSpeed, RideHeading, RideProgress;
    public bool RideBraking;
    internal long RidePedalUntil, NextRidePedalSound, NextRideBrakeSound, NextRideAudio;
    internal double RideAudioSpeed = -1, RideAudioRadar = -1;
    internal bool RideAudioPedalling;
    internal string RideAudioSurface = "";
    internal VehicleEvent RidePendingSounds;
    /// <summary>Handle of this rider's Jolt body while mounted; -1 when
    /// none. Runtime only: saves keep tiles and speeds, never handles.</summary>
    public int RideBody = -1;
    /// <summary>Continuous-walking state: the intent a move packet last
    /// set, the gait, and the body's current speed. Runtime only.</summary>
    public int CharacterHandle = -1;
    public int MoveHeading = -1;
    public bool MoveRunning;
    public long MoveIntentUntil;
    public double MoveSpeed;
    public long LastBlockedNoticeTick = -1000;
    public int UngroundedTicks;
    public bool TapActive;
    public int TapTargetX, TapTargetY;
    /// <summary>Last known continuous position, game units. Written by
    /// the movement post-step and TeleportPlayer; read for tap targets.</summary>
    public double FX, FY;
    public bool Airborne;
    internal bool TouchJumping;
    internal double AirDriveX, AirDriveY;
    public double Vz, AirZ, PeakZ;
    public int FloorZ;
    /// <summary>A jump or fall with momentum lands here instead of
    /// straight below; the tile comes from the physics simulation.</summary>
    public bool HasFallTarget;
    public int FallTX, FallTY, FallTZ;
    public int LastMoveHeading = -1;
    public bool LastStepRunning;
    public ulong DraggingId;
    internal string CarryingPatient = "";
    internal int UnpaidNpcCare;
    internal List<NpcCareLocation> NpcCarePending = new();
    internal List<SavedLandmark> Landmarks = new();
    internal WorkJournal Work = new();
    internal ActivityProgress Activity = new();
    internal bool AnimalSurvey;
    internal (int X, int Y, int Z) LastAnimalSurvey;
    internal long NextActivitySaveNotice;
    internal long NpcVoiceId, NpcVoiceUntil, NextNpcGreeting, NextNpcBikeWarning, NextNpcVoice;
    internal int NpcVoiceRadius;
    internal Npc? NpcVoiceSource;
    internal HashSet<Npc> NpcGreetingContacts = new();
    internal int StudyPageIssued = -1, StudyExamIssued = -1;
    internal long StudyPageTick;
    public bool legBroken;
    public long BoneTicksLeft;
    /// <summary>A fractured skull from running into things head-on over
    /// and over: the same six-minute mend as a leg. Session-only, like
    /// the bump streak that causes it; the account file keeps its shape.</summary>
    public bool skullBroken;
    public long SkullBoneTicksLeft;
    public long ArmBoneTicksLeft, RibBoneTicksLeft;
    public bool ArmFractured => ArmBoneTicksLeft > 0;
    public bool RibsFractured => RibBoneTicksLeft > 0;
    public int BumpStreak;
    public long LastBumpTick = -1000;
    public long LastChatTick;
    internal long LastWhistleTick = -42;
    internal long NextLooseTripTick, NextWeatherSlipTick;
    internal string LastWeather = "", LastWeatherClimate = "";
    internal long BalanceId, BalanceUntil, BalanceDownUntil, NextBallBalanceTick;
    internal int BalanceTapMask;
    internal long NextAnimalAttack;
    public string LastPmFrom = "";
    internal string LastFireSnapshot = "";
    public string JobNpc = "", JobResource = "";
    public int JobCount, JobPay;
    public string TrackKind = "", TrackPerson = "";
    public ulong TrackItem;
    public int TrackX, TrackY, TrackZ;
    public long LastTrackPing;
    public string LeftHand = "", RightHand = "";
    public HashSet<string> BlockedNames = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> MutedNames = new(StringComparer.OrdinalIgnoreCase);
    public List<(string From, string Text)> PendingPms = new();
    public string Channel = ChatRules.DefaultChannel;
    public bool Sitting;
    public long LastStepTick, LastGatherTick;
    public bool NeedsSave;
    internal bool PositionNeedsSave;
    internal long NextPositionSave, SaveRetryAfter;
    public string Name => Account.DisplayName;
    public bool Playing => State == PeerState.Playing;
}

/// <summary>
/// The authoritative server. Owns the world, the accounts, and every
/// outcome; clients send intent and are told what happened. Transport is
/// deliberately not in here: the same server runs behind the encrypted
/// LiteNetLib transport (Program.cs) and behind the in-process loopback
/// the tests use — there is no offline code path to drift, playing alone
/// will be this same server hosted in-process by the client.
/// Outbound packets collect in per-peer outboxes keyed by channel, so a
/// transport drains them onto the right reliability class.
/// </summary>
public sealed partial class GameServer
{
    public const int HealthMax = 1000;
    public const int PositionCheckpointTicks = 5 * 60;
    public const double HearingRangeUnits = 60; // 30 m in 50 cm units

    public World World { get; } = new();
    public MapLoader Loader { get; } = new();
    public AccountRegistry Accounts { get; } = new();
    public ItemCatalogue Items { get; private set; } = null!;
    public NpcRegistry Npcs { get; } = new();
    public List<string> Log { get; } = new();

    private readonly Dictionary<ulong, ConnectedPlayer> _peers = new();
    private readonly Dictionary<ulong, List<(byte Channel, string Json)>> _outbox = new();
    private long _tick;
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    /// <summary>Wire traffic since startup, counted in GameServer so
    /// every transport (and the loopback) reports the same truth.</summary>
    public long SentBytes { get; private set; }
    public long ReceivedBytes { get; private set; }
    public TimeSpan Uptime => DateTime.UtcNow - _startedUtc;
    private int _spawnX = 4, _spawnY = 2, _spawnZ;
    private double _spawnFacing;
    private string _motd = "";
    private string _itemsDir = "", _npcsDir = "", _recipesDir = "", _mapPath = "", _serverDir = "";
    public double ThirstPerMinute = 5.0, HungerPerMinute = 4.0;
    private readonly HashSet<string> _bootstrapAdmins = new(StringComparer.OrdinalIgnoreCase);
    public bool DevAccountsAreAdmin = true;

    public long Tick => _tick;
    public int PlayerCount => _peers.Values.Count(p => p.Playing);
    public int GameHour => (int)(8 + _tick / 3600) % 24;

    public GameServer()
    {
        Items = new ItemCatalogue(World);
    }

    /// <summary>Load world data. The desktop/server keeps its established password-protected stores.</summary>
    public MapLoadResult Load(string mapPath, string itemsDir, string npcsDir, string playersDir,
        string accountKey, string serverDir) => Load(mapPath, itemsDir, npcsDir, playersDir,
            new PassphraseRecordProtection(accountKey),
            string.IsNullOrEmpty(accountKey) ? null : new PassphraseRecordProtection(accountKey + "|Miropia.help-desk"),
            serverDir, accountKey);

    /// <summary>Host-supplied protectors keep account and ticket keys separate.</summary>
    public MapLoadResult Load(string mapPath, string itemsDir, string npcsDir, string playersDir,
        IRecordProtection accounts, IRecordProtection? tickets, string serverDir, string legacyPassphrase = "")
    {
        _itemsDir = itemsDir; _npcsDir = npcsDir; _serverDir = serverDir;
        _mapPath = mapPath; _recipesDir = Path.Combine(serverDir, "recipes");
        Accounts.Init(accounts, playersDir, legacyPassphrase);
        LoadTickets(playersDir, tickets);
        _liveDrafts.Clear(); _liveEditVersion = 0;
        _bootstrapAdmins.Clear();
        LoadRules();
        MapLoadResult result = Loader.Load(World, mapPath);
        _spawnX = result.SpawnX; _spawnY = result.SpawnY; _spawnZ = result.SpawnZ; _spawnFacing = result.SpawnFacing;
        Items.LoadDirectory(itemsDir);
        LoadRecipes(Path.Combine(serverDir, "recipes"));
        foreach (ItemDecl decl in Loader.ItemPlacements) Items.Place(decl.Kind, decl.X, decl.Y, decl.Z);
        Npcs.LoadDirectory(npcsDir);
        RestoreWorldCare();
        LoadWork();
        LoadStudy();
        LoadNpcLife();
        LoadInductionEscort();
        LoadPets();
        LoadWeather(playersDir);
        LoadActivities(playersDir);
        LoadDeveloperPolicy(playersDir);
        string motdPath = Path.Combine(serverDir, "motd.txt");
        if (File.Exists(motdPath)) _motd = MotdForSpeech(File.ReadAllText(motdPath));
        string adminsPath = Path.Combine(serverDir, "admins.txt");
        if (File.Exists(adminsPath))
            foreach (string line in File.ReadAllLines(adminsPath))
            {
                string name = line.Split('#')[0].Trim();
                if (name.Length > 0) _bootstrapAdmins.Add(name);
            }
        foreach (string problem in result.Problems) Log.Add("map: " + problem);
        foreach (string problem in Items.Problems) Log.Add("items: " + problem);
        foreach (string problem in Npcs.Problems) Log.Add("npcs: " + problem);
        return result;
    }

    public static string MotdForSpeech(string raw) =>
        string.Join(" ", raw.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

    // ---- connection lifecycle ----

    public void OnConnect(ulong peerId, bool isLocalConnection = false)
    {
        _peers[peerId] = new ConnectedPlayer { PeerId = peerId, ConnectedTick = _tick, IsLocalConnection = isLocalConnection, Kind = "player" };
        _outbox[peerId] = new List<(byte, string)>();
    }

    public void OnDisconnect(ulong peerId)
    {
        if (!_peers.TryGetValue(peerId, out ConnectedPlayer? p)) return;
        if (p.Playing)
        {
            ReleaseCarriedPatient(p);
            ForgetAnimalPeer(peerId);
            PetOnDisconnect(p);
            Persist(p);
            if (PlayerCount == 1) FlushWeatherClock();
            Broadcast(Packet(Protocol.Notice, ("text", p.Name + " has left."), ("sound", "ui/offline")), Protocol.ChannelEvent, except: peerId);
            Log.Add(p.Account.Name + " left");
        }
        _liveDrafts.Remove(peerId);
        _workshop.Remove(peerId);
        _containers.Remove((peerId, 0));
        _containers.Remove((peerId, 1));
        if (p.RideBody >= 0 && Physics.VehicleExists(p.RideBody)) Physics.RemoveVehicle(p.RideBody);
        if (p.CharacterHandle >= 0 && Physics.CharacterExists(p.CharacterHandle)) Physics.RemoveCharacter(p.CharacterHandle);
        _peers.Remove(peerId);
        _outbox.Remove(peerId);
    }

    public List<(byte Channel, string Json)> Drain(ulong peerId)
    {
        if (!_outbox.TryGetValue(peerId, out var box)) return new List<(byte, string)>();
        var drained = new List<(byte, string)>(box);
        box.Clear();
        return drained;
    }

    public IEnumerable<ConnectedPlayer> AllPlayers() => _peers.Values.Where(p => p.Playing);

    public ConnectedPlayer? Find(ulong peerId) => _peers.TryGetValue(peerId, out ConnectedPlayer? p) ? p : null;

    // ---- packet plumbing ----

    private static string Packet(string action, params (string Key, object? Value)[] fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("action", action);
            foreach (var (key, value) in fields)
            {
                switch (value)
                {
                    case null: writer.WriteNull(key); break;
                    case string s: writer.WriteString(key, s); break;
                    case bool b: writer.WriteBoolean(key, b); break;
                    case int i: writer.WriteNumber(key, i); break;
                    case long l: writer.WriteNumber(key, l); break;
                    case double d: writer.WriteNumber(key, d); break;
                    case JsonElement element: writer.WritePropertyName(key); element.WriteTo(writer); break;
                    default: writer.WriteString(key, value.ToString()); break;
                }
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private void Send(ulong peerId, string json, byte channel = Protocol.ChannelControl)
    {
        if (_outbox.TryGetValue(peerId, out var box)) { box.Add((channel, json)); SentBytes += System.Text.Encoding.UTF8.GetByteCount(json); }
    }

    // Zero is a valid transport peer, so absence of an exclusion is null.
    private void Broadcast(string json, byte channel, ulong? except = null)
    {
        foreach (ConnectedPlayer p in _peers.Values)
            if (p.Playing && p.PeerId != except) Send(p.PeerId, json, channel);
    }

    /// <summary>A sound somebody made, heard by everyone in range — one
    /// packet per listener, because how buried it is depends on the pair.</summary>
    /// <summary>Physics gives a whole flight's impacts at once; the world
    /// must hear them when they would happen, not in one tick. Due sounds
    /// are emitted from Poll.</summary>
    private readonly List<(long Tick, string Sound, int X, int Y, int Z)> _futureSounds = new();

    private void QueueHeardAt(string logical, int x, int y, int z, double delaySeconds)
    {
        long tick = _tick + (long)Math.Round(delaySeconds * 60.0);
        _futureSounds.Add((tick, logical, x, y, z));
    }

    private void StepFutureSounds()
    {
        if (_futureSounds.Count == 0) return;
        for (int i = _futureSounds.Count - 1; i >= 0; i--)
        {
            if (_futureSounds[i].Tick > _tick) continue;
            (long _, string sound, int x, int y, int z) = _futureSounds[i];
            _futureSounds.RemoveAt(i);
            HeardAt(sound, x, y, z);
        }
    }

    // The actor hears personal feedback centered. Nearby players still hear
    // the original world location, and physical world impacts stay positional.
    private void HeardFromPlayer(ConnectedPlayer actor, string logical) =>
        HeardAt(logical, actor.X, actor.Y, actor.Z, origin: actor.PeerId);

    private void HeardAt(string logical, int x, int y, int z, ulong? except = null, double volumeDb = 0, double pitch = 100,
        ulong? origin = null)
    {
        foreach (ConnectedPlayer p in _peers.Values)
        {
            if (!p.Playing || p.PeerId == except) continue;
            bool self = p.PeerId == origin;
            if (!self && !p.Within(x, y, (int)HearingRangeUnits)) continue;
            double blocked = self ? 0 : World.BlockageBetween(p.X, p.Y, p.Z, x, y, z);
            Send(p.PeerId, Packet(Protocol.Heard, ("sound", logical), ("x", x), ("y", y), ("z", z), ("blocked", blocked),
                ("volume_db", volumeDb), ("pitch", pitch), ("self", self)), Protocol.ChannelEvent);
        }
    }

    private void Deny(ulong peerId, string reason) => Send(peerId, Packet(Protocol.Denied, ("reason", reason)));

    // ---- dispatch ----

    public void Receive(ulong peerId, string json)
    {
        ReceivedBytes += System.Text.Encoding.UTF8.GetByteCount(json);
        if (!_peers.TryGetValue(peerId, out ConnectedPlayer? p)) return;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (Exception) { return; } // a malformed packet is a shrug, not a crash
        using (doc)
        {
            JsonElement root = doc.RootElement;
            string action = Str(root, "action");
            if (!p.Playing)
            {
                switch (action)
                {
                    case Protocol.Hello: DoHello(p, root); return;
                    case Protocol.Exists: DoExists(p, root); return;
                    case Protocol.Register: DoRegister(p, root); return;
                    case Protocol.Auth: DoAuth(p, root); return;
                    default: Deny(peerId, "Say hello first."); return;
                }
            }
            if (action != Protocol.Developer && !DeveloperActionEnabled(action, root)) return;
            if ((p.BalanceUntil > 0 || p.BalanceDownUntil > 0) && action is Protocol.Move or Protocol.Turn or
                Protocol.Mount or Protocol.Jump or Protocol.Climb or Protocol.Sit) return;
            if (p.CarryingPatient.Length > 0 && action is Protocol.TakeOut or Protocol.Pickup or Protocol.Gather or Protocol.Throw
                or Protocol.Interact or Protocol.Craft or Protocol.Drag or Protocol.Mount or Protocol.Jump or Protocol.Climb or Protocol.Sit)
            {
                Notice(p, "Your hands are occupied carrying a patient. Take them to hospital reception or press Enter to set them down.");
                return;
            }
            if (HeldWorkSupply(p) is not null && action is Protocol.TakeOut or Protocol.Interact or Protocol.Craft or
                Protocol.Mount or Protocol.Drag or Protocol.Pickup or Protocol.Gather)
            {
                Notice(p, "Your right hand is reserved for a work item. Deliver it before doing that.");
                return;
            }
            switch (action)
            {
                case Protocol.Move: DoMove(p, root); break;
                case Protocol.Turn:
                    p.FacingDouble = MovementUtil.Norm(p.FacingDouble + Num(root, "degrees"));
                    p.PositionNeedsSave = true;
                    SendState(p);
                    if (Bool(root, "announce")) AnnounceTurn(p, p.FacingDouble);
                    break;
                case Protocol.FacingAsk: Notice(p, Compass.Direction(p.RidingKind.Length > 0 ? p.RideHeading : p.FacingDouble)); break;
                case Protocol.Look: Send(p.PeerId, Packet(Protocol.Notice, ("text", DescribeHere(p))), Protocol.ChannelEvent); break;
                case Protocol.Chat: DoChat(p, root); break;
                case Protocol.Channel:
                    string channel = Str(root, "language");
                    p.Channel = ChatRules.ChannelIsKnown(channel) ? channel.ToLowerInvariant() : ChatRules.DefaultChannel;
                    if (!Bool(root, "quiet"))
                        Send(p.PeerId, Packet(Protocol.Notice, ("text", "You are now on the " + ChatRules.ChannelDisplayName(p.Channel) + " channel.")), Protocol.ChannelEvent);
                    break;
                case Protocol.Inventory: Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent); break;
                case Protocol.Gather: DoGather(p); break;
                case Protocol.Pickup: DoPickup(p); break;
                case Protocol.Drop: DoDrop(p, root); break;
                case Protocol.Use: DoUse(p); break;
                case Protocol.Peek: DoPeek(p, root); break;
                case Protocol.Nearby: DoNearby(p); break;
                case Protocol.Talk: DoTalk(p); break;
                case Protocol.Health:
                    Notice(p, DescribeHealth(p)); break;
                case Protocol.TakeOut: DoTakeOut(p, root); break;
                case Protocol.Hand: DoHand(p, root); break;
                case Protocol.Throw: DoThrow(p, root); break;
                case Protocol.Craft: DoCraft(p, root); break;
                case Protocol.Interact: DoInteract(p); break;
                case Protocol.Mount: DoMount(p); break;
                case Protocol.Dismount: DoDismount(p); break;
                case Protocol.Spire: DoSpire(p); break;
                case Protocol.Thirst: Send(p.PeerId, Packet(Protocol.Notice, ("text", SurvivalText("thirst", p.Thirst))), Protocol.ChannelEvent); break;
                case Protocol.Hunger: Send(p.PeerId, Packet(Protocol.Notice, ("text", SurvivalText("hunger", p.Hunger))), Protocol.ChannelEvent); break;
                case Protocol.Build: DoBuild(p, root); break;
                case Protocol.Jump: DoJump(p, Bool(root, "touch")); break;
                case Protocol.Climb: DoClimb(p, root); break;
                case Protocol.Describe: DoDescribeItem(p, root); break;
                case Protocol.Drag: DoDrag(p); break;
                case Protocol.BalanceTap: DoBalanceTap(p, root); break;
                case Protocol.Animal: DoAnimal(p, root); break;
                case Protocol.Pet: DoPet(p, root); break;
                case Protocol.Ticket: DoTicket(p, root); break;
                case Protocol.LiveBuild: DoLiveBuilder(p, root); break;
                case Protocol.Developer: DoDeveloper(p, root); break;
                case Protocol.Activity: DoActivity(p, root); break;
                case Protocol.WeatherAsk: DescribeWeather(p); break;
                case Protocol.Give: DoGive(p, root); break;
                case Protocol.Trade: DoTradeOffer(p); break;
                case Protocol.Sell: DoSell(p, root); break;
                case Protocol.Job: DoWork(p, root); break;
                case Protocol.Track: DoTrack2(p, root); break;
                case Protocol.Landmark: DoLandmark(p, root); break;
                case Protocol.Buy: DoBuy(p, root); break;
                case Protocol.Barter: DoBarter(p, root); break;
                case Protocol.GiveNpc: DoGiveNpc(p, root); break;
                case Protocol.Dirty:
                    Send(p.PeerId, Packet(Protocol.Notice, ("text", $"Dirtiness: {(int)p.Dirtiness} percent. Wetness: {(int)p.Wetness} percent.")), Protocol.ChannelEvent); break;
                case Protocol.Online: DoOnline(p); break;
                case Protocol.Ping:
                    Send(p.PeerId, Packet(Protocol.Pong, ("t", Num(root, "t"))), Protocol.ChannelControl);
                    break;
                case Protocol.Stats:
                    // Only things any player may know: how long the world
                    // has been up, how much data it has moved, how many
                    // are here. No names, no addresses, no accounts.
                    Send(p.PeerId, Packet(Protocol.StatsReply,
                        ("uptime_seconds", (long)Uptime.TotalSeconds), ("online", PlayerCount),
                        ("sent_bytes", SentBytes), ("received_bytes", ReceivedBytes)), Protocol.ChannelControl);
                    break;
                case Protocol.Private: DoPrivate(p, root); break;
                case Protocol.Social: DoSocial(p, root); break;
                case Protocol.Ride: DoRide(p, root); break;
                case Protocol.Sit:
                    if (p.RidingKind.Length > 0 || p.Airborne)
                    { Notice(p, "Get onto solid ground on foot before sitting."); break; }
                    p.Sitting = !p.Sitting;
                    // No speech for this: it has a sound, and narrating
                    // every sit and stand is exactly the chatter
                    // players asked us to stop.
                    // Original rule: sitting settles onto the surface (its fall
                    // sound); standing has its own custom sound.
                    string sitSound = p.Sitting ? $"tiles/{World.SurfaceAt(p.X, p.Y, p.Z)}/fall" : "player/stand";
                    Send(p.PeerId, Packet(Protocol.Notice, ("text", ""), ("sound", sitSound)), Protocol.ChannelEvent);
                    HeardAt(sitSound, p.X, p.Y, p.Z, except: p.PeerId); break;
                case Protocol.Time:
                    Send(p.PeerId, Packet(Protocol.Notice, ("text", $"It is about {GameHour}:00.")), Protocol.ChannelEvent); break;
                case Protocol.Bye: OnDisconnect(peerId); break;
                default:
                    Send(p.PeerId, Packet(Protocol.Notice, ("text", "The server does not know that yet.")), Protocol.ChannelEvent);
                    break;
            }
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string Str(JsonElement e, string name, string fallback) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() :
        e.TryGetProperty(name, out JsonElement s) && s.ValueKind == JsonValueKind.String && double.TryParse(s.GetString(), out double d) ? d : 0;
    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) && v.GetBoolean();

    private string DescribeHere(ConnectedPlayer p) =>
        $"You are in {World.Describe(p.X, p.Y, p.Z)}. The floor is {WeatherSurface(p.X, p.Y, p.Z)}.";

    private void SendState(ConnectedPlayer p)
    {
        Send(p.PeerId, Packet(Protocol.State,
            ("x", p.X), ("y", p.Y), ("z", p.Z), ("facing", p.FacingDouble),
            ("surface", WeatherSurface(p.X, p.Y, p.Z)), ("place", World.Describe(p.X, p.Y, p.Z)),
            ("shower", World.ShowerAt(p.X, p.Y, p.Z).Length > 0)), Protocol.ChannelSnapshot);
    }

    // ---- session ----

    private void DoHello(ConnectedPlayer p, JsonElement root)
    {
        p.PendingName = Str(root, "name");
        p.Nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        p.State = PeerState.Challenged;
        Send(p.PeerId, Packet(Protocol.Challenge, ("nonce", p.Nonce), ("salt", Accounts.ChallengeSalt(p.PendingName))));
    }

    private void DoExists(ConnectedPlayer p, JsonElement root)
    {
        string name = Str(root, "name");
        Send(p.PeerId, Packet(Protocol.ExistsReply, ("name", name), ("exists", Accounts.Exists(name))));
    }

    private void DoRegister(ConnectedPlayer p, JsonElement root)
    {
        var (ok, problem) = Accounts.Register(Str(root, "name"), Str(root, "email"), Str(root, "salt"), Str(root, "hash"),
            (int)Num(root, "birth_year"), (int)Num(root, "birth_month"), (int)Num(root, "birth_day"), out StoredAccount made);
        if (!ok) { Deny(p.PeerId, problem); return; }
        made.X = _spawnX; made.Y = _spawnY; made.Z = _spawnZ; made.Facing = _spawnFacing;
        Accounts.Save(made);
        Log.Add("registered " + made.Name);
        Admit(p, made);
    }

    private void DoAuth(ConnectedPlayer p, JsonElement root)
    {
        if (p.State != PeerState.Challenged) { Deny(p.PeerId, "Say hello first."); return; }
        if (!Accounts.Verify(p.PendingName, p.Nonce, Str(root, "proof"), out StoredAccount acc))
        {
            Log.Add($"AUTH failed for [{p.PendingName}] from peer {p.PeerId}");
            Deny(p.PeerId, "That name and password do not match."); // one message for wrong name and wrong password alike
            p.State = PeerState.New;
            return;
        }
        if (_peers.Values.Any(other => other.Playing && other.Account.Name == acc.Name))
        { Deny(p.PeerId, "That account is already signed in."); return; }
        Admit(p, acc);
    }

    private void Admit(ConnectedPlayer p, StoredAccount acc)
    {
        p.Account = acc;
        (p.NpcCarePending, p.UnpaidNpcCare) = ReadCareData(acc.NpcCareData);
        p.Landmarks = ReadLandmarks(acc.LandmarkData);
        p.Work = ReadWork(acc.WorkData);
        p.Activity = ReadActivityProgress(acc.ActivityData);
        p.DevAdmin = DevAccountsAreAdmin && p.IsLocalConnection; // in-process editing only; a network client cannot claim it
        if (_bootstrapAdmins.Contains(acc.Name) && acc.Rank != StaffRanks.Keystone) { acc.Rank = StaffRanks.Keystone; Accounts.Save(acc); }
        p.State = PeerState.Playing;
        p.NextPositionSave = _tick + PositionCheckpointTicks;
        p.DisplayName = acc.DisplayName;
        p.X = acc.X; p.Y = acc.Y; p.Z = acc.Z; p.FacingDouble = acc.Facing;
        p.Carrying.Deserialise(acc.Inventory);
        RestoreHands(p, acc.HeldItems);
        p.Money = acc.Money;
        // Job contract persists in the account's job field:
        // "npc,resource,count,pay" (the Equalizer restored contracts).
        if (acc.Job.Length > 0)
        {
            string[] jf = acc.Job.Split(',');
            if (jf.Length == 4)
            {
                p.JobNpc = jf[0]; p.JobResource = jf[1];
                int.TryParse(jf[2], out p.JobCount); int.TryParse(jf[3], out p.JobPay);
            }
        }
        p.Thirst = acc.Thirst; p.Hunger = acc.Hunger; p.Dirtiness = acc.Dirtiness; p.Wetness = acc.Wetness;
        LoadSocial(p);
        p.NpcMemories.Load(acc.NpcMemories);
        p.Health = acc.Health <= 0 ? HealthMax / 2 : Math.Min(acc.Health, HealthMax);
        if (p.Channel.Length == 0) p.Channel = ChatRules.DefaultChannel;

        Send(p.PeerId, Packet(Protocol.Joined,
            ("motd", _motd), ("name", acc.DisplayName), ("rank", CanEditWorld(p) ? "admin" : StaffRanks.Canonical(acc.Rank)), ("rank_label", StaffLabel(p)),
            ("ticket_staff", CanHandleTickets(p)), ("edit_world", CanEditWorld(p)), ("x", p.X), ("y", p.Y), ("z", p.Z), ("facing", p.FacingDouble),
            ("surface", WeatherSurface(p.X, p.Y, p.Z)), ("place", World.Describe(p.X, p.Y, p.Z)),
            ("shower", World.ShowerAt(p.X, p.Y, p.Z).Length > 0), ("online", PlayerCount), ("carrying", SerialiseBag(p)), ("money", p.Money), ("health", p.Health),
            ("left_name", p.LeftHand.Length == 0 ? "" : Items.DisplayOf(p.LeftHand)),
            ("right_name", HeldWorkSupply(p)?.DisplayName ?? (p.RightHand.Length == 0 ? "" : Items.DisplayOf(p.RightHand)))));
        Send(p.PeerId, Packet(Protocol.World,
            ("doors", Loader.SerialiseDoorPositions()), ("states", Loader.SerialiseDoorStates()),
            ("ambiences", Loader.SerialiseAmbiences()), ("music", Loader.SerialiseDefaultMusic()),
            ("music_zones", Loader.SerialiseMusicZones())), Protocol.ChannelEvent);
        Broadcast(Packet(Protocol.Notice, ("text", acc.DisplayName + " has arrived."), ("sound", "ui/online")), Protocol.ChannelEvent, except: p.PeerId);
        SendFires(p);
        CheckPetOnJoin(p);
        PublishWeather(p);
        AnnounceTicketInbox(p);
        SendControlFlags(p);
        ReconcileActivityUpdate(p);
        Log.Add(acc.Name + " signed in");
    }

    public bool Persist(ConnectedPlayer p)
    {
        if (!p.Playing) return false;
        p.Account.Job = p.JobNpc.Length == 0 ? "" : $"{p.JobNpc},{p.JobResource},{p.JobCount},{p.JobPay}";
        p.Account.X = p.X; p.Account.Y = p.Y; p.Account.Z = p.Z; p.Account.Facing = p.FacingDouble;
        p.Account.Inventory = p.Carrying.Serialise();
        p.Account.HeldItems = SaveHands(p);
        p.Account.NpcCareData = WriteCareData(p);
        p.Account.LandmarkData = WriteLandmarks(p);
        p.Account.WorkData = WriteWork(p.Work);
        p.Account.PetData = WritePet(p);
        p.Account.ActivityData = WriteActivityProgress(p.Activity);
        p.Account.Money = p.Money; p.Account.Health = p.Health;
        p.Account.Thirst = p.Thirst; p.Account.Hunger = p.Hunger;
        p.Account.Dirtiness = p.Dirtiness; p.Account.Wetness = p.Wetness;
        SaveSocial(p);
        p.Account.NpcMemories = p.NpcMemories.Serialise();
        bool saved = Accounts.Save(p.Account);
        if (saved)
        {
            p.NeedsSave = p.PositionNeedsSave = false;
            p.NextPositionSave = _tick + PositionCheckpointTicks;
            p.SaveRetryAfter = 0;
        }
        else
        {
            p.SaveRetryAfter = _tick + PositionCheckpointTicks;
            Log.Add($"Could not save account {p.Account.Name}; the account file was not replaced.");
        }
        return saved;
    }

    // ---- actions ----

    private void DoChat(ConnectedPlayer p, JsonElement root)
    {
        string text = ChatRules.Clamp(Str(root, "text"));
        if (text.Length == 0) return;
        if (_tick - p.LastChatTick < 10) return; // server-side rate limit; chat is speech, spam is unusable
        p.LastChatTick = _tick;
        if (HandleCommand(p, text, medicalOnly: true)) return;
        foreach (ConnectedPlayer other in _peers.Values)
        {
            if (!other.Playing || other.Channel != p.Channel) continue;
            if (!other.Within(p.X, p.Y, (int)HearingRangeUnits)) continue;
            Send(other.PeerId, Packet(Protocol.Said, ("who", p.Name), ("text", text)), Protocol.ChannelEvent);
        }
    }

    private void DoGather(ConnectedPlayer p)
    {
        if (_tick - p.LastGatherTick < Movement.WalkStepTicks) return;
        p.LastGatherTick = _tick;
        string resource = World.GatherableFrom(World.SurfaceAt(p.X, p.Y, p.Z));
        if (resource.Length == 0)
        {
            Send(p.PeerId, Packet(Protocol.Notice, ("text", "There is nothing to take from the ground here.")), Protocol.ChannelEvent);
            return;
        }
        p.Carrying.Add(resource);
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
        HeardFromPlayer(p, "items/get/" + resource);
    }

    private void DoPickup(ConnectedPlayer p)
    {
        LooseItem? item = Items.NearestWithin(p.X, p.Y, p.Z, 1);
        if (item is null)
        {
            Send(p.PeerId, Packet(Protocol.Notice, ("text", "There is nothing here to pick up.")), Protocol.ChannelEvent);
            return;
        }
        Items.Remove(item);
        p.Carrying.Add(item.ItemKind);
        if (item.WaterKind.Length > 0 && item.WaterServings > 0) p.Carrying.Add(item.WaterKind, item.WaterServings);
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
        HeardFromPlayer(p, "items/get/" + item.ItemKind);
    }

    private void DoDrop(ConnectedPlayer p, JsonElement root)
    {
        string item = Str(root, "item").ToLowerInvariant();
        bool fill = item == "mug" && Bool(root, "fill_mug");
        if (fill && p.Carrying.CountOf("water") == 0 && p.Carrying.CountOf("boiled_water") == 0)
        { Notice(p, "Put some water in your bag before setting down a filled mug."); return; }
        if (!p.Carrying.Take(item))
        {
            Send(p.PeerId, Packet(Protocol.Notice, ("text", "You are not carrying that.")), Protocol.ChannelEvent);
            return;
        }
        string liquid = "";
        if (fill) liquid = p.Carrying.Take("water") ? "water" : p.Carrying.Take("boiled_water") ? "boiled_water" : "";
        if (item == "opened_water_bottle" && p.Carrying.Take("stored_water")) liquid = "stored_water";
        LooseItem dropped = Items.Place(item, p.X, p.Y, p.Z);
        if (item == "ball") HeardAt("items/drop/ball", p.X, p.Y, p.Z);
        if (liquid.Length > 0 || item == "water_bottle")
        {
            dropped.WaterServings = 1; dropped.WaterKind = liquid; dropped.OfferedBy = p.Account.Name;
            Notice(p, $"You set down {(fill ? "a mug of water" : "the water bottle")}. A thirsty dog can come drink.");
        }
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Carrying, ("list", SerialiseBag(p))), Protocol.ChannelEvent);
    }

    private void OpenOrCloseDoor(Door door)
    {
        door.IsOpen = !door.IsOpen;
        door.Apply();
        Broadcast(Packet(Protocol.DoorUpdate,
            ("index", door.Index), ("name", door.Name), ("open", door.IsOpen),
            ("x", door.Cx), ("y", door.Cy), ("z", door.Cz), ("material", door.Material)), Protocol.ChannelEvent);
    }

    private void DoUse(ConnectedPlayer p)
    {
        if (FeatureOn("work") && TryUseWorkSupply(p)) return;
        // Ball context: held, it is thrown; on the ground in front and
        // within foot reach, it is kicked. Everything else falls through
        // to the usual uses, so Space is unchanged without a ball.
        if (p.CarryingPatient.Length == 0)
        {
            if (FeatureOn("animals") && TryWhistle(p)) return;
            if (TryUseMedicine(p)) return;
            if (TryBallUse(p)) return;
            if (FeatureOn("fire") && TryFireUse(p)) return;
            if (TryEatDrink(p)) return;
        }
        if (p.CarryingPatient.Length == 0 && GroundCraftingBookWithinReach(p)) { OpenCraftingBook(p); return; }
        if (Loader.SignHere(p.X, p.Y, p.Z) is { } sign)
        {
            Send(p.PeerId, Packet(Protocol.Notice, ("text", sign.Text)), Protocol.ChannelEvent);
            return;
        }
        if (Loader.ReachableDoor(p.X, p.Y, p.Z) is { } door)
        {
            OpenOrCloseDoor(door);
            return;
        }
        if (p.CarryingPatient.Length == 0 && !p.Airborne && p.Thirst > 0 && World.IsWater(World.SurfaceAt(p.X, p.Y, p.Z)))
        {
            p.Thirst = Math.Max(0, p.Thirst - 35);
            Notice(p, "You drink from the water here.");
            HeardFromPlayer(p, "player/drink");
            return;
        }
        Send(p.PeerId, Packet(Protocol.Notice, ("text", "There is nothing here to use.")), Protocol.ChannelEvent);
    }

    private void DoPeek(ConnectedPlayer p, JsonElement root)
    {
        int x = (int)Num(root, "x"), y = (int)Num(root, "y"), z = (int)Num(root, "z");
        string kind = "empty", name = World.ZoneAt(x, y, z), sound = "";
        if (Items.AtTile(x, y, z) is { } item) { kind = "item"; name = item.Describe(); }
        else if (World.SolidAt(x, y, z) is { } solid) { kind = "wall"; name = solid.Name; sound = "walls/" + solid.Material; }
        else if (World.DoorwayAt(x, y, z) is { } way) { kind = "doorway"; name = way.Name; }
        Send(p.PeerId, Packet(Protocol.Peeked, ("x", x), ("y", y), ("z", z), ("kind", kind), ("name", name), ("sound", sound),
            ("purpose", Str(root, "purpose"))), Protocol.ChannelEvent);
    }

    private void DoNearby(ConnectedPlayer p)
    {
        foreach (Npc npc in Npcs.All)
            if (!npc.CareHidden && npc.Within(p.X, p.Y, (int)HearingRangeUnits))
                Send(p.PeerId, Packet(Protocol.NearbyReply, ("name", npc.DisplayName), ("x", npc.X), ("y", npc.Y), ("kind", npc.Animal is null ? "person" : "animal")), Protocol.ChannelEvent);
        var entries = new List<string>();
        foreach (ConnectedPlayer other in _peers.Values)
            if (other.Playing && other.PeerId != p.PeerId && other.Within(p.X, p.Y, (int)HearingRangeUnits))
                entries.Add($"{other.Name},{other.X},{other.Y},{other.Z}");
        foreach (Npc npc in Npcs.All)
            if (!npc.CareHidden && npc.Within(p.X, p.Y, (int)HearingRangeUnits))
                entries.Add($"{npc.DisplayName},{npc.X},{npc.Y},{npc.Z}");
        Send(p.PeerId, Packet(Protocol.NearbyReply, ("list", string.Join(";", entries))), Protocol.ChannelEvent);
    }

    private void DoTalk(ConnectedPlayer p)
    {
        if (!FeatureOn("npcs")) { Notice(p, "People are paused in this world."); return; }
        if (TryCareTalk(p)) return;
        Npc? npc = ReachablePerson(p, 3);
        if (npc is null)
        {
            Send(p.PeerId, Packet(Protocol.Notice, ("text", "There is nobody here to talk to.")), Protocol.ChannelEvent);
            return;
        }
        string text = npc.Say("default");
        if (p.NpcMemories.TryRecall(npc.Id, out bool gift))
        {
            text = npc.LineFor("returning", text);
            if (gift) text = npc.LineFor("thanks_again", text);
        }
        if (p.NpcMemories.Remember(npc)) p.NeedsSave = true;
        SpeakToPlayer(p, npc, text);
    }

    // ---- the tick ----

    /// <summary>Advance the simulation. Physics, NPCs and persistence run
    /// per tick; input arrives whenever it arrives and is never gated on
    /// this, or a press could be dropped by a tick boundary.</summary>
    public void Poll(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            _tick++;
            StepBallBalance(); StepWeather(); StepActivities();
            if (FeatureOn("survival")) StepSurvival();
            if (FeatureOn("cooking")) StepCooking();
            if (FeatureOn("fire")) StepFires();
            StepBodies(); StepAirborne(); StepBody();
            if (FeatureOn("tracking")) StepTracking();
            if (FeatureOn("bag")) StepUnderfoot();
            StepFutureSounds();
            if (FeatureOn("npcs"))
            {
                StepNpcRoutines();
                if (FeatureOn("npc_life")) StepNpcLife();
                if (FeatureOn("work")) StepInductionEscort();
            }
            if (FeatureOn("animals")) StepAnimals();
            // Snapshots at 20 Hz: state for self, peers for everyone else.
            if (_tick % 3 == 0)
            {
                foreach (ConnectedPlayer p in _peers.Values)
                {
                    if (!p.Playing) continue;
                    SendState(p);
                    var peers = _peers.Values
                        .Where(o => o.Playing && o.PeerId != p.PeerId && o.Within(p.X, p.Y, (int)HearingRangeUnits))
                        .Select(o => $"{o.Name},{o.X},{o.Y},{o.Z},{World.BlockageBetween(p.X, p.Y, p.Z, o.X, o.Y, o.Z):0.###}");
                    Send(p.PeerId, Packet(Protocol.Peers, ("list", string.Join(";", peers))), Protocol.ChannelSnapshot);
                }
            }
            // Only network peers consume a remote connection slot while signing in.
            var silent = _peers.Values.Where(p => !p.Playing && !p.IsLocalConnection && _tick - p.ConnectedTick > 30 * 60).Select(p => p.PeerId).ToList();
            foreach (ulong id in silent) { Log.Add($"peer {id} never signed in; dropping"); _peers.Remove(id); _outbox.Remove(id); }
            // Walks, turns and coasting change only the checkpoint. Avoid
            // running the account KDF for every step; item/money changes
            // still save on the next tick, and disconnect flushes both.
            foreach (ConnectedPlayer p in _peers.Values)
                if (p.Playing && _tick >= p.SaveRetryAfter &&
                    (p.NeedsSave || (p.PositionNeedsSave && _tick >= p.NextPositionSave))) Persist(p);
        }
    }
}

/// <summary>Angle helpers shared with the client's facing maths.</summary>
public static class MovementUtil
{
    public static double Norm(double degrees)
    {
        double a = degrees % 360.0;
        return a < 0 ? a + 360.0 : a;
    }
}
