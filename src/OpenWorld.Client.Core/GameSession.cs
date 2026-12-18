using OpenWorld.Engine.Input;
using System.Text.Json;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Timing;
using OpenWorld.Engine.World;
using OpenWorld.Engine.Forms;
using OpenWorld.Shared;

namespace OpenWorld.Client;

/// <summary>
/// One signed-in session: authenticate, then run the world loop —
/// transport pumped, packets rendered as speech and positional sound,
/// keys turned into intents the server judges. Remote players are
/// rendered through interpolators fed by the snapshot stream, so other
/// people glide instead of teleporting.
/// </summary>
public sealed partial class GameSession : IDisposable
{
    private readonly IGameLink _link;
    private readonly SpeechOutput _speech;
    private readonly WorldAudio _audio;
    private readonly AmbiencePlayer _ambience;
    private readonly FireAudio _fireAudio;
    private readonly BikeAudio _bikeAudio;
    private double _rideRadarMetres = -1;
    private int _showerLoop = -1;
    private bool _showering;
    private readonly WeatherAudio _weatherAudio;
    private readonly MusicPlayer _music;
    private (string Ambiences, string Zones, string Music)? _pendingWorldSound;
    private (string Kind, string Roof)? _pendingWeather;
    private readonly IClientPresentation _screens;
    private readonly TickClock _clock = TickClock.FromStopwatch();
    private readonly Dictionary<string, RemoteInterpolator> _remotes = new(StringComparer.OrdinalIgnoreCase);

    public int X, Y, Z;
    public double Facing;
    public string Surface = "", Place = "", CarryingList = "";
    private int _carryingRevision;
    private readonly Queue<(GameKey Key, long Deadline)> _handQueries = new();
    public bool InWorld { get; private set; }
    public bool IsStaff { get; private set; }
    /// <summary>Turning granularity from settings (degrees per press).</summary>
    public int TurnStep = 45;
    /// <summary>How distances and weights are spoken (settings). The
    /// server sends units and kilograms; sentences are made here.</summary>
    /// <summary>Player beacons (F4): a repeating tone at each nearby
    /// player's position, so people are findable by ear.</summary>
    public bool BeaconsOn;
    public Action<bool>? BeaconsChanged;
    public string ChatChannel { get; set; } = ChatRules.DefaultChannel;
    public Action<string>? ChatChannelChanged;
    private long _lastBeaconTick;
    public const string BeaconSound = "ui/playerbeacon";
    public SizingMetric Sizing = SizingMetric.Metres;
    public WeightMetric WeightUnits = WeightMetric.Kilograms;
    /// <summary>Salt and password-hash from the last successful
    /// authentication — what a saved sign-in may keep. Never a password.</summary>
    public string AuthenticatedSalt { get; private set; } = "";
    public string AuthenticatedHash { get; private set; } = "";
    public string AuthenticationFailure { get; private set; } = "";
    private int _lastX, _lastY;
    private bool _denied;
    private RecipeEntry[]? _pendingRecipeBook;
    private string[]? _landmarkNames;
    private string _onlineList = "";
    private long _pingSentAt;
    private int _money = -1;
    private bool _running;
    public Func<ClientInput?>? AlternativeControls { get; set; }
    public Action? ToggleKeyboardSounds { get; set; }

    private string _statsReply = "";
    private string _denyReason = "";

    public GameSession(IGameLink link, SpeechOutput speech, WorldAudio audio, IClientPresentation screens)
    {
        _link = link; _speech = speech; _audio = audio; _screens = screens;
        _ambience = new AmbiencePlayer(audio);
        _fireAudio = new FireAudio(audio);
        _bikeAudio = new BikeAudio(audio);
        _weatherAudio = new WeatherAudio(audio);
        _music = audio.CreateMusicPlayer();
    }

    public void Dispose()
    {
        _ambience.Clear();
        _fireAudio.Clear();
        _bikeAudio.Stop();
        _riding = false;
        _ducking = false;
        _rideRadarMetres = -1;
        SetShowerAudio(false);
        _weatherAudio.Clear();
        _music.Clear();
        _pendingWorldSound = null;
        _pendingWeather = null;
        InWorld = false;
    }

    /// <summary>Advance transport + simulation once (forms and menus
    /// call this so the world never stops under a screen).</summary>
    public void PumpOnce()
    {
        // A release must reach the live session even while a form has the input focus.
        if (InWorld && _ducking && _screens.ReleaseInterruptedDuck()) HandleWorldControl(WorldControl.DuckEnd);
        int ticks = _clock.Advance();
        _link.Pump(ticks);
        foreach (string json in _link.DrainIncoming()) HandlePacket(json);
        if (InWorld && !_link.Ready)
        {
            Dispose();
            _speech.Say("The connection to the world was lost. Return to the main menu to reconnect.", SpeechPriority.Critical);
        }
        if (ticks > 0)
        {
            _bikeAudio.Radar(InWorld && _riding, _rideRadarMetres, _clock.TickCount);
            _weatherAudio.Step(ticks);
            _audio.Pump();
        }
    }

    private void PumpRaw(int ticks)
    {
        _link.Pump(ticks);
        if (ticks > 0) { _weatherAudio.Step(ticks); _audio.Pump(); }
    }

    /// <summary>hello → challenge → auth, or register (which admits).
    /// Waits with the transport pumping; other packets arriving during
    /// the wait are handled normally, never swallowed.</summary>
    public bool Authenticate(Credentials creds, bool register)
    {
        AuthenticationFailure = "";
        _denied = false;
        if (register)
        {
            string salt = ClientPasswords.NewSalt();
            string hash = ClientPasswords.Hash(salt, creds.Password);
            AuthenticatedSalt = salt; AuthenticatedHash = hash;
            _link.SendPacket(Packets.Make(Protocol.Register,
                ("name", creds.Name), ("email", creds.Email), ("salt", salt), ("hash", hash),
                ("birth_year", creds.BirthYear), ("birth_month", creds.BirthMonth), ("birth_day", creds.BirthDay)));
        }
        else
        {
            _link.SendPacket(Packets.Make(Protocol.Hello, ("name", creds.Name)));
            JsonElement? challenge = WaitFor(Protocol.Challenge, 10000);
            if (challenge is null) return DenyAuthentication("The server did not answer. Check the address and try again.");
            string salt = Packets.Str(challenge.Value, "salt"), nonce = Packets.Str(challenge.Value, "nonce");
            string hash = ClientPasswords.Hash(salt, creds.Password);
            AuthenticatedSalt = salt; AuthenticatedHash = hash;
            _link.SendPacket(Packets.Make(Protocol.Auth, ("proof", ClientPasswords.Proof(hash, nonce))));
        }
        long deadline = Environment.TickCount64 + 10000;
        while (Environment.TickCount64 < deadline)
        {
            PumpOnce();
            if (InWorld) return true;
            if (_denied) return DenyAuthentication(_denyReason);
            Thread.Sleep(5);
        }
        return DenyAuthentication("Signing in timed out.");
    }

    /// <summary>Sign in from a saved hash: hello, check the server's
    /// salt is the one the hash belongs to, prove against the nonce.
    /// No password exists on this machine to type or to steal.</summary>
    public bool AuthenticateSaved(string name, string savedHash, string savedSalt)
    {
        AuthenticationFailure = "";
        _denied = false;
        _link.SendPacket(Packets.Make(Protocol.Hello, ("name", name)));
        JsonElement? challenge = WaitFor(Protocol.Challenge, 10000);
        if (challenge is null) return DenyAuthentication("The server did not answer.");
        if (Packets.Str(challenge.Value, "salt") != savedSalt)
            return DenyAuthentication("The saved sign-in no longer matches. Type your password instead.");
        AuthenticatedSalt = savedSalt; AuthenticatedHash = savedHash;
        _link.SendPacket(Packets.Make(Protocol.Auth, ("proof", ClientPasswords.Proof(savedHash, Packets.Str(challenge.Value, "nonce")))));
        long deadline = Environment.TickCount64 + 10000;
        while (Environment.TickCount64 < deadline)
        {
            PumpOnce();
            if (InWorld) return true;
            if (_denied) return DenyAuthentication(_denyReason);
            Thread.Sleep(5);
        }
        return DenyAuthentication("Signing in timed out.");
    }

    private bool DenyAuthentication(string reason)
    {
        AuthenticationFailure = string.IsNullOrWhiteSpace(reason) ? "This account could not sign in." : reason;
        if (!_screens.UsesNativeChoices) _speech.Say(AuthenticationFailure, SpeechPriority.Critical);
        return false;
    }

    private JsonElement? WaitFor(string action, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            PumpRaw(_clock.Advance());
            foreach (string json in _link.DrainIncoming())
            {
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (Packets.Str(doc.RootElement, "action") == action) return doc.RootElement.Clone();
                    HandlePacket(json);
                }
                catch (Exception) { }
            }
            Thread.Sleep(5);
        }
        return null;
    }

    private void SetShowerAudio(bool active)
    {
        if (active == _showering) return;
        _showering = active;
        if (active) _showerLoop = _audio.LoopHere("shower/shower", -12);
        else { _audio.Stop(_showerLoop); _showerLoop = -1; }
    }

    private static string NpcSpeechLine(JsonElement packet)
    {
        string distance = Packets.Str(packet, "distance");
        string lead = distance.Length > 0 ? distance : "says";
        return $"{Packets.Str(packet, "who")} {lead}: {Packets.Str(packet, "text")}";
    }

    public void HandlePacket(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); } catch (Exception) { return; }
        using (doc)
        {
            JsonElement r = doc.RootElement;
            switch (Packets.Str(r, "action"))
            {
                case Protocol.Joined:
                    InWorld = true;
                    X = (int)Packets.Num(r, "x"); Y = (int)Packets.Num(r, "y"); Z = (int)Packets.Num(r, "z");
                    Facing = Packets.Num(r, "facing"); Surface = Packets.Str(r, "surface"); Place = Packets.Str(r, "place");
                    _lastX = X; _lastY = Y;
                    IsStaff = Packets.Has(r, "edit_world") ? Packets.Bool(r, "edit_world") : Packets.Str(r, "rank") == "admin";
                    _audio.SetListener(X, Y, Z, Facing);
                    SetShowerAudio(Packets.Bool(r, "shower"));
                    if (_pendingWorldSound is { } worldSound)
                    {
                        LoadWorldSound(worldSound);
                        _pendingWorldSound = null;
                    }
                    if (_pendingWeather is { } weather)
                    {
                        _weatherAudio.Set(weather.Kind, weather.Roof);
                        _pendingWeather = null;
                    }
                    if (Packets.Str(r, "motd") is { Length: > 0 } motd) _speech.Say(motd, SpeechPriority.Response);
                    if (ChatChannel != ChatRules.DefaultChannel && ChatRules.ChannelIsKnown(ChatChannel))
                        _link.SendPacket(Packets.Make(Protocol.Channel, ("language", ChatChannel), ("quiet", true)), Protocol.ChannelEvent);
                    string left = Packets.Str(r, "left_name"), right = Packets.Str(r, "right_name");
                    string hands = (left.Length == 0 ? "" : $" You are holding {left} in your left hand.") +
                                   (right.Length == 0 ? "" : $" You are holding {right} in your right hand.");
                    string help = _screens.UsesNativeChoices ? "Hold for actions or use the Actions button." : "Press question mark for the keys.";
                    _speech.Say($"You are in {Place}. The floor is {Surface}.{hands} {help}", SpeechPriority.Response);
                    break;
                case Protocol.World:
                    if (Packets.Bool(r, "geometry_only")) break;
                    var packedSound = (Packets.Str(r, "ambiences"), Packets.Str(r, "music_zones"), Packets.Str(r, "music"));
                    if (InWorld) LoadWorldSound(packedSound);
                    else _pendingWorldSound = packedSound;
                    break;
                case Protocol.State:
                    X = (int)Packets.Num(r, "x"); Y = (int)Packets.Num(r, "y"); Z = (int)Packets.Num(r, "z");
                    Facing = Packets.Num(r, "facing"); Surface = Packets.Str(r, "surface"); Place = Packets.Str(r, "place");
                    _audio.SetListener(X, Y, Z, Facing);
                    if (InWorld) SetShowerAudio(Packets.Bool(r, "shower"));
                    if (InWorld) _music.Update(X, Y, Z);
                    if (Packets.Has(r, "blocked") && r.GetProperty("blocked").ValueKind == JsonValueKind.True)
                        _speech.Say($"Blocked by {Packets.Str(r, "blocker")}.", SpeechPriority.Response);
                    _lastX = X; _lastY = Y; // own footsteps are local at intent time (aidocks/05)
                    break;
                case Protocol.Heard:
                {
                    string sound = Packets.Str(r, "sound");
                    double volumeDb = Math.Clamp(Packets.Num(r, "volume_db"), -60, 6);
                    double pitch = Packets.Has(r, "pitch") ? Math.Clamp(Packets.Num(r, "pitch"), 40, 180) : 100;
                    if (Packets.Bool(r, "self")) _audio.PlayOwn(sound, volumeDb, pitch);
                    else _audio.PlayAt(sound, (int)Packets.Num(r, "x"), (int)Packets.Num(r, "y"), (int)Packets.Num(r, "z"),
                        volumeDb: volumeDb, pitchPercent: pitch, blockage: Packets.Num(r, "blocked"));
                    break;
                }
                case Protocol.Said:
                    _speech.Say($"{Packets.Str(r, "who")} says: {Packets.Str(r, "text")}", SpeechPriority.Response);
                    break;
                case Protocol.Spoke:
                    _speech.Say(NpcSpeechLine(r), SpeechPriority.Response);
                    break;
                case Protocol.NpcAmbient:
                {
                    long voice = (long)Packets.Num(r, "voice");
                    string mode = Packets.Str(r, "mode");
                    if (mode == "stop") _speech.StopTrackedAmbient(voice);
                    else if (mode == "warning" && InWorld) _speech.Say(NpcSpeechLine(r), SpeechPriority.Critical);
                    else if (InWorld && !_screens.PumpingScreen) _speech.SayTrackedAmbient(voice, NpcSpeechLine(r));
                    break;
                }
                case Protocol.Tracked:
                    if (Packets.Has(r, "relative"))
                    {
                        string mode = Packets.Str(r, "mode");
                        if (mode == "landmark")
                        {
                            _speech.Say(LandmarkCue(Packets.Str(r, "name"), (int)Packets.Num(r, "dx"), (int)Packets.Num(r, "dy"),
                                (int)Packets.Num(r, "dz"), Packets.Num(r, "facing"), Sizing), SpeechPriority.Response);
                            break;
                        }
                        if (!Packets.Bool(r, "tracking"))
                        {
                            _speech.Say(mode switch
                            {
                                "arrived" => $"You have arrived at {Packets.Str(r, "name")}.",
                                "lost" => "Whatever you were following is gone.",
                                "stop" => "You stop following.",
                                _ => "You are not following anything."
                            }, SpeechPriority.Response);
                            break;
                        }
                        if (mode == "ping")
                        {
                            if (Packets.Str(r, "kind") == "animal") _audio.PlayAt(BeaconSound, (int)Packets.Num(r, "x"), (int)Packets.Num(r, "y"), (int)Packets.Num(r, "z"), -16);
                            break;
                        }
                        int dx = (int)Packets.Num(r, "x") - X, dy = (int)Packets.Num(r, "y") - Y;
                        int dist = (int)Math.Round(Math.Sqrt(dx * dx + dy * dy));
                        int headingTo = OpenWorld.Server.Movement.HeadingTowards(dx, dy);
                        int rel = ((headingTo - (int)Facing) % 360 + 360) % 360;
                        string dir = rel switch { 0 => "straight ahead", 45 => "ahead to your right", 90 => "to your right", 135 => "behind to your right", 180 => "behind you", 225 => "behind to your left", 270 => "to your left", 315 => "ahead to your left", _ => "ahead" };
                        _speech.Say($"{Packets.Str(r, "name")}: {Measure.SayDistance(dist, Sizing)}, {dir}.", SpeechPriority.Response);
                    }
                    else
                        _speech.Say($"{Packets.Str(r, "name")}: {Measure.SayDistance((int)Packets.Num(r, "distance"), Sizing)}, {Packets.Str(r, "direction")}.", SpeechPriority.Response);
                    break;
                case Protocol.Trackables:
                    OpenTrackables(Packets.Str(r, "kind"), Packets.Str(r, "list"));
                    break;
                case Protocol.BalanceCue:
                    long balanceId = (long)Packets.Num(r, "id");
                    switch (Packets.Str(r, "outcome"))
                    {
                        case "start":
                            _ballBalanceId = balanceId;
                            _speech.Say("Ball underfoot! Tap three different arrows, fast.", SpeechPriority.Critical);
                            break;
                        case "recovered" when _ballBalanceId == balanceId:
                            _ballBalanceId = 0;
                            _speech.Say("You regain your balance.", SpeechPriority.Response);
                            break;
                        case "fell" when _ballBalanceId == balanceId:
                            _ballBalanceId = 0;
                            _speech.Say("The ball rolls under you. You fall.", SpeechPriority.Response);
                            break;
                        case "canceled" when _ballBalanceId == balanceId:
                            _ballBalanceId = 0;
                            break;
                    }
                    break;
                case Protocol.WorkMenu:
                    OpenWorkMenu(r);
                    break;
                case Protocol.WorkGuide:
                    _speech.Say(LandmarkCue(Packets.Str(r, "name"), (int)Packets.Num(r, "dx"), (int)Packets.Num(r, "dy"),
                        (int)Packets.Num(r, "dz"), Packets.Num(r, "facing"), Sizing) + " " + Packets.Str(r, "approach"), SpeechPriority.Response);
                    break;
                case Protocol.StaffRank:
                    IsStaff = Packets.Bool(r, "builder");
                    _canControlWorld = Packets.Bool(r, "developer");
                    break;
                case Protocol.ActivityMenu:
                    OpenActivityMenu(r);
                    break;
                case Protocol.ActivityEditor:
                    if (IsStaff) OpenActivityEditor(r);
                    break;
                case Protocol.BuilderEditor:
                    if (IsStaff) new BuilderScreens(_screens, _speech, (json, ch) => _link.SendPacket(json, ch), PumpOnce).ReceiveLiveEditor(r);
                    break;
                case Protocol.TicketMenu:
                    OpenHelpDesk(r);
                    break;
                case Protocol.DeveloperFlags:
                    ReadDeveloperFlags(r);
                    break;
                case Protocol.DeveloperControls:
                    OpenDeveloperControls(r);
                    break;
                case Protocol.ContentEditor:
                    EditContentLine(r);
                    break;
                case Protocol.WeatherState:
                    var localWeather = (Packets.Str(r, "kind"), Packets.Str(r, "roof"));
                    if (!InWorld) { _pendingWeather = localWeather; break; }
                    _weatherAudio.Set(localWeather.Item1, localWeather.Item2);
                    if (!_screens.PumpingScreen && Packets.Str(r, "announce") is { Length: > 0 } forecast)
                        _speech.Say(forecast, SpeechPriority.Ambient);
                    break;
                case Protocol.PetMenu:
                    OpenPetMenu(r);
                    break;
                case Protocol.AnimalSurvey:
                    if (InWorld && !_screens.PumpingScreen && r.TryGetProperty("entries", out var surveyed) && surveyed.ValueKind == JsonValueKind.Array)
                    {
                        string cue = string.Join(" ", surveyed.EnumerateArray().Take(2).Select(a => LandmarkCue(Packets.Str(a, "Name"),
                            (int)Packets.Num(a, "Dx"), (int)Packets.Num(a, "Dy"), (int)Packets.Num(a, "Dz"), Packets.Num(r, "facing"), Sizing)));
                        _speech.Say(cue + (Packets.Bool(r, "found") ? " Animal found. Locator off." : ""), SpeechPriority.Ambient);
                    }
                    break;
                case Protocol.AnimalMenu:
                    OpenAnimalMenu(r);
                    break;
                case Protocol.AnimalSupply:
                    OpenAnimalSupplies(r);
                    break;
                case Protocol.Offer:
                    OpenTrade(Packets.Str(r, "who"), Packets.Str(r, "sells"), Packets.Str(r, "buys"), Packets.Str(r, "closed"), Packets.Str(r, "npc"));
                    break;
                case Protocol.Notice:
                    if (Packets.Has(r, "money")) _money = (int)Packets.Num(r, "money");
                    if (Packets.Str(r, "text") is { Length: > 0 } noticeText)
                        _speech.Say(noticeText, SpeechPriority.Response);
                    // A sound rides only on announcements that matter
                    // (blackouts, denials). Routine information speaks
                    // and leaves it at that.
                    bool important = Packets.Has(r, "important") && r.GetProperty("important").ValueKind == JsonValueKind.True;
                    if (Packets.Str(r, "sound") is { Length: > 0 } uiSound && (important || Packets.Str(r, "text").Length == 0))
                        _audio.PlayUi(uiSound);
                    break;
                case Protocol.Carrying:
                    CarryingList = Packets.Str(r, "list");
                    _carryingRevision++;
                    break;
                case Protocol.NearbyReply:
                {
                    if (!Packets.Has(r, "list")) break;
                    string list = Packets.Str(r, "list");
                    if (list.Length == 0) { _speech.Say("Nobody is nearby.", SpeechPriority.Response); break; }
                    var parts = list.Split(';').Select(e =>
                    {
                        string[] f = e.Split(',');
                        if (f.Length < 4 || !int.TryParse(f[1], out int ex) || !int.TryParse(f[2], out int ey)) return f[0];
                        int d = (int)Math.Round(Math.Sqrt((ex - X) * (ex - X) + (ey - Y) * (ey - Y)));
                        return $"{f[0]}, {Measure.SayDistance(d, Sizing)}";
                    });
                    _speech.Say("Nearby: " + string.Join(", ", parts) + ".", SpeechPriority.Response);
                    break;
                }
                case Protocol.Peeked:
                    if (Packets.Has(r, "distance"))
                        _speech.Say($"{Packets.Str(r, "name")}, {Measure.SayDistance((int)Packets.Num(r, "distance"), Sizing)}", SpeechPriority.Response);
                    else
                        _speech.Say(Packets.Str(r, "name"), SpeechPriority.Response);
                    break;
                case Protocol.DoorUpdate:
                    _audio.PlayAt(_audio.DoorSound(Packets.Str(r, "material"), r.GetProperty("open").GetBoolean()),
                                  (int)Packets.Num(r, "x"), (int)Packets.Num(r, "y"), (int)Packets.Num(r, "z"));
                    break;
                case Protocol.Peers:
                {
                    string list = Packets.Str(r, "list");
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string entry in list.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] f = entry.Split(',');
                        if (f.Length < 4) continue;
                        seen.Add(f[0]);
                        if (!_remotes.TryGetValue(f[0], out RemoteInterpolator? interp))
                            _remotes[f[0]] = interp = new RemoteInterpolator();
                        interp.AddSnapshot(_clock.TickCount,
                            WorldMath.ToMetres(int.Parse(f[1])), WorldMath.ToMetres(int.Parse(f[2])), WorldMath.ToMetres(int.Parse(f[3])));
                    }
                    foreach (string gone in _remotes.Keys.Where(k => !seen.Contains(k)).ToList()) _remotes.Remove(gone);
                    break;
                }
                case "hands":
                    if (Packets.Str(r, "text") is { Length: > 0 } handText) _speech.Say(handText, SpeechPriority.Response);
                    else if (_handQueries.TryDequeue(out var query) && Environment.TickCount64 <= query.Deadline)
                    {
                        string leftStatus = HandDescription(r, "left", "Left");
                        string rightStatus = HandDescription(r, "right", "Right");
                        _speech.Say(query.Key == GameKey.D1 ? leftStatus : query.Key == GameKey.D2 ? rightStatus : leftStatus + " " + rightStatus, SpeechPriority.Response);
                    }
                    break;
                case Protocol.Pong:
                    if (_pingSentAt > 0)
                    {
                        _speech.Say($"Ping: {Environment.TickCount64 - _pingSentAt} milliseconds.", SpeechPriority.Response);
                        _pingSentAt = 0;
                    }
                    break;
                case Protocol.StatsReply:
                    _statsReply = json;
                    break;
                case Protocol.OnlineReply:
                    _onlineList = Packets.Str(r, "list");
                    break;
                case Protocol.Private:
                    _speech.Say($"Private message from {Packets.Str(r, "who")}: {Packets.Str(r, "text")}", SpeechPriority.Response);
                    _audio.PlayUi("ui/pm");
                    break;
                case Protocol.LandmarkList:
                    if (r.TryGetProperty("names", out var names) && names.ValueKind == JsonValueKind.Array)
                        _landmarkNames = names.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String)
                            .Select(n => n.GetString()!).Where(n => n.Length is > 0 and <= 40).Take(24).ToArray();
                    break;
                case Protocol.RecipeRead:
                    _pendingRecipeBook = RecipeBook.Read(r);
                    break;
                case Protocol.Riding:
                    _riding = Packets.Bool(r, "on");
                    _rideRadarMetres = _riding && Packets.Has(r, "radar_metres") ? Packets.Num(r, "radar_metres") : -1;
                    string rideKind = Packets.Str(r, "kind");
                    if (rideKind.Length == 0) rideKind = _rideAudioKind;
                    else _rideAudioKind = rideKind;
                    string rideSurface = Packets.Str(r, "surface");
                    var rideCues = (VehicleEvent)(int)Packets.Num(r, "sfx");
                    if (Packets.Str(r, "events") == "thrown") rideCues |= VehicleEvent.Thrown;
                    _bikeAudio.Update(_riding, Math.Clamp(Packets.Num(r, "speed"), 0, BikeAudio.MaxSpeed),
                        Packets.Bool(r, "pedalling"), rideCues, rideSurface.Length == 0 ? Surface : rideSurface, rideKind);
                    _bikeAudio.Radar(InWorld && _riding, _rideRadarMetres, _clock.TickCount);
                    break;
                case Protocol.Fires:
                    _fireAudio.Update(Packets.Str(r, "list"));
                    break;
                case Protocol.Denied:
                    _denied = true; _denyReason = Packets.Str(r, "reason");
                    break;
            }
        }
    }

    private void LoadWorldSound((string Ambiences, string Zones, string Music) sound)
    {
        _ambience.Load(sound.Ambiences);
        _music.Load(sound.Zones, sound.Music);
        _music.Update(X, Y, Z);
    }

    /// <summary>Sampled render positions of other players (metres) —
    /// the spatializer consumes these; exposed for tests/tools.</summary>
    public IEnumerable<(string Name, double X, double Y, double Z)> RemotePositions()
    {
        foreach (var (name, interp) in _remotes)
            if (interp.TrySample(_clock.TickCount, out double x, out double y, out double z))
                yield return (name, x, y, z);
    }

    private void PumpWorldMenu()
    {
        PumpOnce();
        if (!InWorld || !BeaconsOn || _clock.TickCount - _lastBeaconTick < 60) return;
        _lastBeaconTick = _clock.TickCount;
        foreach (var (_, bx, by, bz) in RemotePositions())
            _audio.PlayAtRendered(BeaconSound, bx, by, bz);
    }

    public void Run()
    {
        while (InWorld)
        {
            PumpOnce();
            if (!InWorld) return;
            if (_pendingRecipeBook is { } read)
            {
                _pendingRecipeBook = null;
                ReadCraftingBook(read);
                continue;
            }
            if (BeaconsOn && _clock.TickCount - _lastBeaconTick >= 60)
            {
                _lastBeaconTick = _clock.TickCount;
                foreach (var (_, bx, by, bz) in RemotePositions())
                    _audio.PlayAtRendered(BeaconSound, bx, by, bz);
            }
            if (_screens.TryRead(out var input))
            {
                _speech.InterruptForInput();
                if (input.ToggleKeyboardSounds) { ToggleKeyboardSounds?.Invoke(); continue; }
                if (input.OpenActions)
                {
                    if (AlternativeControls?.Invoke() is not { } chosen || !InWorld) continue;
                    input = chosen;
                }
                if (input.WorldControl != WorldControl.None)
                {
                    HandleWorldControl(input.WorldControl);
                    continue;
                }
                var (key, typed, shift, alt, control) = (input.Key, input.Typed, input.Shift, input.Alt, input.Control);
                if (alt && key == GameKey.D) { OpenDeveloperDesk(); continue; }
                string binding = key == GameKey.A && shift ? "Shift+A" : key == GameKey.P && alt ? "Alt+P" :
                    key == GameKey.Space && control ? "Ctrl+Space" : key == GameKey.R && shift ? "Shift+R" :
                    typed == '/' ? "Slash" : key.ToString();
                if (_blockedKeys.Contains(binding)) continue;
                if (alt && key == GameKey.P) { SendPet("menu"); continue; }
                if (HandleWorldKey(key, typed, shift, control, alt)) return;
            }
            else Thread.Sleep(2);
        }
    }

    /// <summary>Returns true to leave the world.</summary>
    private long _ballBalanceId;

    private bool HandleWorldKey(GameKey key, char typed, bool shift, bool control, bool alt)
    {
        if (_ballBalanceId != 0)
        {
            string arrow = key switch { GameKey.Up => "up", GameKey.Down => "down", GameKey.Left => "left", GameKey.Right => "right", _ => "" };
            if (arrow.Length > 0)
            {
                _link.SendPacket(Packets.Make(Protocol.BalanceTap, ("id", _ballBalanceId), ("arrow", arrow)), Protocol.ChannelEvent);
                return false;
            }
        }
        if (_screens.UsesWindowsWorldControls && !shift && !control && !alt)
        {
            WorldControl remap = key switch
            {
                GameKey.Q => WorldControl.TurnLeft,
                GameKey.E => WorldControl.TurnRight,
                GameKey.Left => WorldControl.StepLeft,
                GameKey.Right => WorldControl.StepRight,
                GameKey.F => WorldControl.CheckFacing,
                _ => WorldControl.None,
            };
            if (remap != WorldControl.None) { HandleWorldControl(remap, touch: false); return false; }
        }
        // Shift+E is not a separate crafting shortcut on Windows.
        if (_screens.UsesWindowsWorldControls && key is GameKey.Q or GameKey.E or GameKey.Left or GameKey.Right)
            return false;
        switch (key)
        {
            case GameKey.Escape:
                _link.SendPacket(Packets.Make(Protocol.Bye));
                return true;
            case GameKey.Up:
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("drive", 1)), Protocol.ChannelIntent);
                else Move(1, 0, _running);
                return false;
            case GameKey.Down:
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("brake", 1)), Protocol.ChannelIntent);
                else Move(-1, 0, _running);
                return false;
            case GameKey.A: SendAnimal(shift ? "track_list" : "survey"); return false;
            case GameKey.Q: Move(0, -1, _running); return false;
            case GameKey.D: Move(0, 1, _running); return false;
            case GameKey.Left:
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("steer", -1)), Protocol.ChannelIntent);
                else Turn(-TurnStep);
                return false;
            case GameKey.Right:
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("steer", 1)), Protocol.ChannelIntent);
                else Turn(TurnStep);
                return false;
            case GameKey.Enter: _link.SendPacket(Packets.Make(Protocol.Talk), Protocol.ChannelEvent); return false;
            case GameKey.Space:
                _link.SendPacket(Packets.Make(control ? Protocol.Jump : Protocol.Use), Protocol.ChannelEvent); return false;
            case GameKey.G:
                _link.SendPacket(Packets.Make(shift ? Protocol.Gather : Protocol.Pickup), Protocol.ChannelEvent); return false;
            case GameKey.P: _link.SendPacket(Packets.Make(Protocol.Nearby), Protocol.ChannelEvent); return false;
            case GameKey.L: _link.SendPacket(Packets.Make(Protocol.Look), Protocol.ChannelEvent); return false;
            case GameKey.T: _link.SendPacket(Packets.Make(Protocol.Interact), Protocol.ChannelEvent); return false;
            case GameKey.Y: TrackList("npcs"); return false;
            case GameKey.N:
                _link.SendPacket(Packets.Make(Protocol.Track, ("mode", shift ? "stop" : "query")), Protocol.ChannelEvent); return false;
            case GameKey.K: TrackList("places"); return false;
            case GameKey.H: _link.SendPacket(Packets.Make(Protocol.Health), Protocol.ChannelEvent); return false;
            case GameKey.M: TrackList("items"); return false;
            case GameKey.I:
                if (_screens.UsesInventoryGestures && !shift) GestureInventory();
                else BagMenu();
                return false;
            case GameKey.D1 or GameKey.D2 or GameKey.D3 when _screens.UsesInventoryGestures:
                AskHands(key);
                return false;
            case GameKey.Z: HandMenu(_screens.UsesNativeChoices && shift ? 1 : 0); return false;
            case GameKey.X: _link.SendPacket(Packets.Make(Protocol.Trade), Protocol.ChannelEvent); return false;
            case GameKey.E: return false;
            case GameKey.B: MountToggle(); return false;
            case GameKey.J: SendWork("menu"); return false;
            case GameKey.W:
                if (shift) { _link.SendPacket(Packets.Make(Protocol.Dirty), Protocol.ChannelEvent); return false; }
                _running = !_running;
                _speech.Say(_running ? "Running." : "Walking.", SpeechPriority.Response);
                return false;
            case GameKey.PageUp: _link.SendPacket(Packets.Make(Protocol.Climb, ("up", true)), Protocol.ChannelIntent); return false;
            case GameKey.PageDown: _link.SendPacket(Packets.Make(Protocol.Climb, ("up", false)), Protocol.ChannelIntent); return false;
            case GameKey.R: _link.SendPacket(Packets.Make(shift ? Protocol.Spire : Protocol.Sit), Protocol.ChannelEvent); return false;
            case GameKey.F1: OnlinePlayersForm(); return false;
            case GameKey.F2: ServerInfo(); return false;
            case GameKey.F3 when shift:
                _pingSentAt = Environment.TickCount64;
                _link.SendPacket(Packets.Make(Protocol.Ping, ("t", (double)_pingSentAt)), Protocol.ChannelControl);
                return false;
            case GameKey.F4:
                BeaconsOn = !BeaconsOn;
                BeaconsChanged?.Invoke(BeaconsOn);
                _speech.Say(BeaconsOn ? "Player beacons on." : "Player beacons off.", SpeechPriority.Response);
                return false;
            case GameKey.F5:
                int language = _screens.Choose($"Chat channel. Current: {ChatRules.ChannelDisplayName(ChatChannel)}.",
                    ChatRules.ChannelNames.ToList(), PumpOnce);
                if (language >= 0)
                {
                    ChatChannel = ChatRules.ChannelIds[language];
                    _link.SendPacket(Packets.Make(Protocol.Channel, ("language", ChatChannel)), Protocol.ChannelEvent);
                    ChatChannelChanged?.Invoke(ChatChannel);
                }
                return false;
            case GameKey.F6: OpenLandmarks(); return false;
            case GameKey.F7: SendAnimal("list"); return false;
            case GameKey.F12: SendActivity("menu"); return false;
            case GameKey.F11: SendDesk("menu"); return false;
            case GameKey.F10: _link.SendPacket(Packets.Make(Protocol.WeatherAsk), Protocol.ChannelEvent); return false;
            case GameKey.F9: _speech.Say("The pet menu moved to Alt plus P.", SpeechPriority.Response); return false;
            case GameKey.F8:
                _speech.Say("The developer menu moved to Alt plus D.", SpeechPriority.Response);
                return false;
            case GameKey.S: _link.SendPacket(Packets.Make(Protocol.Thirst), Protocol.ChannelEvent); return false;
            case GameKey.V: _link.SendPacket(Packets.Make(Protocol.Thirst), Protocol.ChannelEvent); return false;
            case GameKey.U: _link.SendPacket(Packets.Make(Protocol.Hunger), Protocol.ChannelEvent); return false;
            case GameKey.C: _link.SendPacket(Packets.Make(Protocol.Time), Protocol.ChannelEvent); return false;
            default:
                if (typed == '/')
                {
                    string text = _screens.AskText("Chat", "Say", PumpOnce);
                    if (text.Length > 0) _link.SendPacket(Packets.Make(Protocol.Chat, ("text", text)), Protocol.ChannelEvent);
                    return false;
                }
                if (typed == '.') { _link.SendPacket(Packets.Make(Protocol.Drag), Protocol.ChannelEvent); return false; }
                if (typed == '?') WorldHelp.Open(_screens, _audio, PumpOnce, () => InWorld);
                return false;
        }
    }

    private bool _ducking;

    private void HandleWorldControl(WorldControl control, bool touch = true)
    {
        switch (control)
        {
            case WorldControl.TouchForward:
                if (_blockedKeys.Contains("Up")) break;
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("drive", 1)), Protocol.ChannelEvent);
                else Move(1, 0, _running, touch: true);
                break;
            case WorldControl.TouchBack:
                if (_blockedKeys.Contains("Down")) break;
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("brake", 1)), Protocol.ChannelEvent);
                else Move(-1, 0, _running, touch: true);
                break;
            case WorldControl.StepLeft:
                if (!_riding && !_blockedKeys.Contains("Q")) Move(0, -1, _running, touch);
                break;
            case WorldControl.StepRight:
                if (!_riding && !_blockedKeys.Contains("D")) Move(0, 1, _running, touch);
                break;
            case WorldControl.TurnLeft:
            case WorldControl.TurnRight:
                int side = control == WorldControl.TurnLeft ? -1 : 1;
                if (_blockedKeys.Contains(side < 0 ? "Left" : "Right")) break;
                if (_riding) _link.SendPacket(Packets.Make(Protocol.Ride, ("steer", side), ("announce", true)), Protocol.ChannelEvent);
                else _link.SendPacket(Packets.Make(Protocol.Turn, ("degrees", side * 45), ("announce", true)), Protocol.ChannelEvent);
                break;
            case WorldControl.TouchJump:
                if (!_blockedKeys.Contains("Ctrl+Space"))
                    _link.SendPacket(Packets.Make(Protocol.Jump, ("touch", true)), Protocol.ChannelEvent);
                break;
            case WorldControl.DuckStart:
            case WorldControl.DuckEnd:
                bool ducking = control == WorldControl.DuckStart;
                if (_ducking != ducking)
                {
                    _ducking = ducking;
                    _speech.Say(ducking ? "ducking" : "unducked", SpeechPriority.Response);
                }
                break;
            case WorldControl.CheckFacing:
                _link.SendPacket(Packets.Make(Protocol.FacingAsk), Protocol.ChannelEvent);
                break;
        }
    }

    private readonly FootstepCadence _footstepCadence = new();

    private void Move(int forward, int strafe, bool running, bool touch = false)
    {
        // Keep first-step feedback immediate, but a keyboard's repeated
        // packets must not sound like a separate footstep every repeat.
        if (touch || _footstepCadence.ShouldPlay(Environment.TickCount64, running))
            _audio.PlayOwn("tiles/" + Surface);
        _link.SendPacket(Packets.Make(Protocol.Move, ("forward", forward), ("strafe", strafe), ("running", running), ("tap", true), ("touch", touch)), touch ? Protocol.ChannelEvent : Protocol.ChannelIntent);
    }

    private void Turn(double degrees) =>
        _link.SendPacket(Packets.Make(Protocol.Turn, ("degrees", degrees)), Protocol.ChannelIntent);


    /// <summary>F1: everyone online, as a form. Arrow through the
    /// names (each is selected as you land on it, like a list box),
    /// Tab to mute and block check boxes, a private message button,
    /// and OK to save. Nothing changes until OK — Cancel throws the
    /// changes away. OK and Cancel also answer to the engine-wide
    /// shortcuts (Alt+O / Alt+C by default).</summary>

    public static string LandmarkCue(string name, int dx, int dy, int dz, double facing, SizingMetric sizing)
    {
        if (dx == 0 && dy == 0 && dz == 0) return $"You are at {name}.";
        int distance = (int)Math.Round(Math.Sqrt((double)dx * dx + (double)dy * dy));
        string elevation = dz == 0 ? "" : $", {Measure.SaySize(Math.Abs(dz), sizing)} {(dz > 0 ? "above you" : "below you")}";
        if (distance == 0) return $"{name}: directly {(dz > 0 ? "above" : "below")} you by {Measure.SaySize(Math.Abs(dz), sizing)}.";
        double angle = Math.Atan2(dx, dy) * 180.0 / Math.PI;
        int relative = ((int)Math.Round((angle - facing) / 45.0) % 8 + 8) % 8;
        string[] directions = { "straight ahead", "ahead to your right", "to your right", "behind to your right",
                                "behind you", "behind to your left", "to your left", "ahead to your left" };
        return $"{name}: {Measure.SayDistance(distance, sizing)}, {directions[relative]}{elevation}.";
    }

    private void OpenLandmarks()
    {
        int operation = _screens.Choose("Landmarks. Directions are straight-line guidance, not a route.",
            new() { "Save this spot", "Get direction and distance", "Remove a saved spot" }, PumpOnce, keepOpen: () => InWorld);
        if (operation < 0) return;
        if (operation == 0)
        {
            string name = _screens.AskText("Save your current position", "Landmark name, up to 40 characters", PumpOnce);
            if (InWorld && name.Length > 0) SendLandmark("save", name);
            return;
        }
        _landmarkNames = null;
        SendLandmark("list", "");
        long deadline = Environment.TickCount64 + 2000;
        while (_landmarkNames is null && InWorld && Environment.TickCount64 < deadline) { PumpOnce(); Thread.Sleep(5); }
        if (!InWorld) return;
        if (_landmarkNames is null) { _speech.Say("This server didn't send a landmark list.", SpeechPriority.Response); return; }
        if (_landmarkNames.Length == 0) { _speech.Say("You have no saved landmarks yet.", SpeechPriority.Response); return; }
        string[] choices = _landmarkNames;
        int pick = _screens.Choose(operation == 1 ? "Get directions to which landmark?" : "Remove which landmark?",
            choices.ToList(), PumpOnce, keepOpen: () => InWorld);
        if (pick < 0) return;
        if (operation == 1) SendLandmark("guide", choices[pick]);
        else if (_screens.Choose($"Remove {choices[pick]}?", new() { "Keep it", "Remove it" }, PumpOnce, keepOpen: () => InWorld) == 1)
            SendLandmark("remove", choices[pick]);
    }

    private void SendLandmark(string op, string name) =>
        _link.SendPacket(Packets.Make(Protocol.Landmark, ("op", op), ("name", name)), Protocol.ChannelEvent);

    private void TrackList(string mode) =>
        _link.SendPacket(Packets.Make(Protocol.Track, ("mode", mode)), Protocol.ChannelEvent);

    /// <summary>The follow menus (M things, K places, Y people): the
    /// server lists what could be followed, nearest first; choosing one
    /// starts the follow, and the last entry stops following.</summary>
    private void OpenTrackables(string kind, string list)
    {
        var labels = new List<string>();
        var entries = new List<string>();
        foreach (string entry in list.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = entry.Split(',', 6);
            if (parts.Length < 6) continue;
            entries.Add(entry);
            labels.Add(parts[5]);
        }
        labels.Add("Stop following");
        int pick = _screens.Choose("Follow what?", labels, PumpOnce);
        if (pick < 0) return;
        if (pick >= entries.Count)
        { _link.SendPacket(Packets.Make(Protocol.Track, ("mode", "stop")), Protocol.ChannelEvent); return; }
        string[] f = entries[pick].Split(',', 6);
        string trackKind = f[1] == "item" ? "item" : f[1] == "person" ? "person" : "place";
        _link.SendPacket(Packets.Make(Protocol.Track,
            ("mode", "start"), ("kind", trackKind),
            ("id", int.TryParse(f[0], out int id) ? id : 0),
            ("name", f[1] == "person" ? f[0] : f[5]),
            ("x", int.Parse(f[2])), ("y", int.Parse(f[3])), ("z", int.Parse(f[4]))), Protocol.ChannelEvent);
    }

    private void SendWork(string op, string id = "", string revision = "", string choice = "") =>
        _link.SendPacket(Packets.Make(Protocol.Job, ("op", op), ("id", id), ("revision", revision), ("choice", choice)), Protocol.ChannelEvent);

    private void OpenWorkMenu(JsonElement packet)
    {
        if (!packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var options = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Label").Length > 0).Take(33).ToArray();
        if (options.Length == 0) return;
        int i = _screens.Choose(Packets.Str(packet, "title"), options.Select(e => Packets.Str(e, "Label")).ToList(), PumpOnce, keepOpen: () => InWorld);
        if (i < 0) return;
        string op = Packets.Str(options[i], "Op");
        if (op == "cancel" && _screens.Choose("Abandon this assignment? You will not be paid.", ["Keep working", "Abandon assignment"],
            PumpOnce, keepOpen: () => InWorld) != 1) return;
        SendWork(op, Packets.Str(options[i], "Id"), Packets.Str(packet, "revision"), Packets.Str(options[i], "Choice"));
    }

    private void SendAnimal(string op, string id = "", string item = "", string from = "") =>
        _link.SendPacket(Packets.Make(Protocol.Animal, ("op", op), ("id", id), ("item", item), ("from", from)), Protocol.ChannelEvent);

    private void OpenAnimalMenu(JsonElement packet)
    {
        if (!packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var animals = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Id").Length > 0).Take(20).ToArray();
        if (animals.Length == 0) { _speech.Say("No animals nearby.", SpeechPriority.Response); return; }
        var labels = animals.Select(e => LandmarkCue(Packets.Str(e, "Name"), (int)Packets.Num(e, "Dx"), (int)Packets.Num(e, "Dy"),
            (int)Packets.Num(e, "Dz"), Packets.Num(packet, "facing"), Sizing) + " " + Packets.Str(e, "Status") + ".").ToList();
        bool tracking = Packets.Bool(packet, "tracking_selection");
        int pick = _screens.Choose(tracking ? "Choose an animal to track" : "Nearby animals", labels, PumpOnce, keepOpen: () => InWorld);
        if (pick < 0) return;
        string id = Packets.Str(animals[pick], "Id"), name = Packets.Str(animals[pick], "Name");
        if (tracking) { SendAnimal("track", id); return; }
        bool owned = Packets.Bool(animals[pick], "Owned"), isPet = Packets.Bool(animals[pick], "IsPet");
        bool adoptable = Packets.Bool(animals[pick], "Adoptable");
        var actions = new List<string> { "Check condition" };
        if (!isPet || owned) actions.Add("Offer food");
        if (!isPet) actions.Add("Offer water");
        if (adoptable) actions.Add("Adopt");
        if (owned) actions.Add("Open pet menu");
        if (!isPet) actions.Add("Attack");
        int action = _screens.Choose(name, actions, PumpOnce, keepOpen: () => InWorld);
        if (action < 0) return;
        switch (actions[action])
        {
            case "Check condition": SendAnimal("inspect", id); break;
            case "Offer food": SendAnimal("feed_options", id); break;
            case "Offer water": SendAnimal("water_options", id); break;
            case "Open pet menu": SendPet("menu"); break;
            case "Adopt":
                if (_screens.Choose($"Adopt {name}? You can have one dog.", ["Not now", "Adopt"], PumpOnce, keepOpen: () => InWorld) == 1)
                    SendPet("adopt", id);
                break;
            case "Attack":
                if (_screens.Choose($"Attack {name}? It may fight back.", ["Cancel", "Attack"], PumpOnce, keepOpen: () => InWorld) == 1)
                    SendAnimal("attack", id);
                break;
        }
    }

    private void SendPet(string op, string id = "") =>
        _link.SendPacket(Packets.Make(Protocol.Pet, ("op", op), ("id", id)), Protocol.ChannelEvent);

    private void OpenPetMenu(JsonElement packet)
    {
        if (!packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var list = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Label").Length > 0).Take(32).ToArray();
        if (list.Length == 0) return;
        int i = _screens.Choose(Packets.Str(packet, "title"), list.Select(e => Packets.Str(e, "Label")).ToList(), PumpOnce, keepOpen: () => InWorld);
        if (i >= 0) SendPet(Packets.Str(list[i], "Op"), Packets.Str(list[i], "Id"));
    }

    private void OpenAnimalSupplies(JsonElement packet)
    {
        if (!packet.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return;
        var supplies = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Packets.Str(e, "Item").Length > 0).Take(32).ToArray();
        string name = Packets.Str(packet, "name"), op = Packets.Str(packet, "op");
        if (op is not ("feed" or "water")) return;
        if (supplies.Length == 0)
        {
            _speech.Say(op == "feed" ? "You have no suitable food in your hands or bag." : "You have no water in your hands or bag.", SpeechPriority.Response);
            return;
        }
        int pick = _screens.Choose($"Offer {name} what?", supplies.Select(e => Packets.Str(e, "Label")).ToList(), PumpOnce, keepOpen: () => InWorld);
        if (pick >= 0) SendAnimal(op, Packets.Str(packet, "id"), Packets.Str(supplies[pick], "Item"), Packets.Str(supplies[pick], "From"));
    }

    /// <summary>The trade screen for whoever is beside you: their own
    /// prices both ways, plus bartering and giving from your bag.</summary>
    private void OpenTrade(string who, string sells, string buys, string closed, string npc)
    {
        var labels = new List<string>();
        var actions = new List<(string Verb, string Item)>();
        foreach (string e in sells.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = e.Split(','); if (f.Length < 2) continue;
            labels.Add($"Buy {f[0]} for {f[1]} coins"); actions.Add((Protocol.Buy, f[0]));
        }
        foreach (string e in buys.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] f = e.Split(','); if (f.Length < 2) continue;
            labels.Add($"Sell {f[0]} for {f[1]} coins"); actions.Add((Protocol.Sell, f[0]));
        }
        if (closed.Length == 0)
        {
            labels.Add("Offer something in exchange"); actions.Add((Protocol.Barter, ""));
        }
        labels.Add($"Give {who} something");
        actions.Add((Protocol.GiveNpc, ""));
        int pick = _screens.Choose(closed.Length == 0 ? $"Trade with {who}" : closed, labels, PumpOnce);
        if (pick < 0) return;
        var (verb, item) = actions[pick];
        if (item.Length == 0)
        {
            string chosen = ChooseFromBag(verb == Protocol.Barter ? "Offer what?" : "Give what?");
            if (chosen.Length == 0) return;
            item = chosen;
        }
        _link.SendPacket(Packets.Make(verb, ("item", item), ("npc", npc)), Protocol.ChannelEvent);
    }

    private void OnlinePlayersForm()
    {
        _onlineList = "";
        _link.SendPacket(Packets.Make(Protocol.Online), Protocol.ChannelEvent);
        long deadline = Environment.TickCount64 + 2000;
        while (_onlineList.Length == 0 && Environment.TickCount64 < deadline) { PumpOnce(); Thread.Sleep(5); }
        var people = _onlineList.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Split(','))
            .Where(f => f.Length >= 3)
            .Select(f => (Name: f[0], Muted: f[1] == "1", Blocked: f[2] == "1"))
            .ToList();
        if (people.Count == 0) { _speech.Say("Nobody else is online.", SpeechPriority.Response); return; }

        // Local edits, committed only by OK: leaving a person records
        // their row, landing on a person loads theirs.
        var edits = people.Select(p => (p.Name, p.Muted, p.Blocked)).ToList();
        var form = new AudioForm(_speech);
        ListControl names = form.AddList("Who is online", people.Select(p => p.Name));
        CheckBoxControl mute = form.AddCheckBox("Mute (their private messages wait quietly until you unmute)");
        CheckBoxControl block = form.AddCheckBox("Block (they cannot send you private messages at all)");
        ButtonControl pm = form.AddButton("Private message");
        ButtonControl ok = form.AddButton("OK", isDefault: true);
        form.AddButton("Cancel", isCancel: true);

        int current = 0;
        void LoadRow(int i)
        {
            current = i;
            mute.Checked = edits[i].Muted;
            block.Checked = edits[i].Blocked;
        }
        void SaveRow()
        {
            edits[current] = (edits[current].Name, mute.Checked, block.Checked);
        }
        LoadRow(0);
        form.SelectionChanged += list => { SaveRow(); LoadRow(names.SelectedIndex); };
        while (true)
        {
            _screens.RunForm(form, PumpOnce);
            if (form.Pressed == pm)
            {
                SaveRow();
                string who = edits[current].Name;
                form.ResetOutcome();
                string text = _screens.AskText($"Private message to {who}", "Message", PumpOnce);
                if (text.Length > 0)
                    _link.SendPacket(Packets.Make(Protocol.Private, ("to", who), ("text", text)), Protocol.ChannelEvent);
                form.Focus(names, announce: false);
                _speech.Say($"{who} is selected. OK saves your mute and block changes.", SpeechPriority.Response);
                continue;
            }
            if (form.Pressed == ok)
            {
                SaveRow();
                for (int i = 0; i < edits.Count; i++)
                {
                    if (edits[i].Muted == people[i].Muted && edits[i].Blocked == people[i].Blocked) continue;
                    _link.SendPacket(Packets.Make(Protocol.Social,
                        ("name", edits[i].Name), ("mute", edits[i].Muted), ("block", edits[i].Blocked)), Protocol.ChannelEvent);
                }
                _speech.Say("Saved.", SpeechPriority.Response);
                return;
            }
            if (form.Cancelled || (form.Pressed is not null && form.Pressed != pm && form.Pressed != ok))
            {
                _speech.Say("Changes thrown away.", SpeechPriority.Response);
                return;
            }
        }
    }


    private void ServerInfo()
    {
        _statsReply = "";
        _link.SendPacket(Packets.Make(Protocol.Stats), Protocol.ChannelControl);
        long deadline = Environment.TickCount64 + 2000;
        while (_statsReply.Length == 0 && Environment.TickCount64 < deadline) { PumpOnce(); Thread.Sleep(5); }
        if (_statsReply.Length == 0) { _speech.Say("The server did not answer.", SpeechPriority.Response); return; }
        try
        {
            using var doc = JsonDocument.Parse(_statsReply);
            JsonElement r = doc.RootElement;
            long up = (long)Packets.Num(r, "uptime_seconds");
            _speech.Say($"Server uptime: {FormatUptime(up)}. Players online: {(int)Packets.Num(r, "online")}. " +
                        $"Data sent: {FormatBytes((long)Packets.Num(r, "sent_bytes"))}. Data received: {FormatBytes((long)Packets.Num(r, "received_bytes"))}.",
                        SpeechPriority.Response);
        }
        catch (Exception) { _speech.Say("The server info could not be read.", SpeechPriority.Response); }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " bytes";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} kilobytes";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / 1048576.0:0.##} megabytes";
        return $"{bytes / 1073741824.0:0.##} gigabytes";
    }

    public static string FormatUptime(long seconds)
    {
        long days = seconds / 86400, hours = seconds % 86400 / 3600, minutes = seconds % 3600 / 60, secs = seconds % 60;
        var parts = new List<string>();
        if (days > 0) parts.Add($"{days} day{(days == 1 ? "" : "s")}");
        if (hours > 0) parts.Add($"{hours} hour{(hours == 1 ? "" : "s")}");
        if (minutes > 0) parts.Add($"{minutes} minute{(minutes == 1 ? "" : "s")}");
        parts.Add($"{secs} second{(secs == 1 ? "" : "s")}");
        return string.Join(", ", parts);
    }

    private bool _riding;
    private string _rideAudioKind = "bike";
    private void MountToggle() => _link.SendPacket(Packets.Make(_riding ? Protocol.Dismount : Protocol.Mount), Protocol.ChannelEvent);

    private void AskHands(GameKey key)
    {
        while (_handQueries.TryPeek(out var stale) && Environment.TickCount64 > stale.Deadline) _handQueries.Dequeue();
        if (_handQueries.Count >= 8) return;
        _handQueries.Enqueue((key, Environment.TickCount64 + 2000));
        _link.SendPacket(Packets.Make(Protocol.Hand, ("query", "1")), Protocol.ChannelEvent);
    }

    private static string HandDescription(JsonElement packet, string side, string title)
    {
        string held = Packets.Str(packet, side + "_name");
        if (held.Length == 0) held = Packets.Str(packet, side);
        return held.Length == 0 ? $"{title} hand is empty." : $"{title} hand: {held}.";
    }

    private void GestureInventory()
    {
        int revision = _carryingRevision;
        _link.SendPacket(Packets.Make(Protocol.Inventory), Protocol.ChannelEvent);
        long deadline = Environment.TickCount64 + 2000;
        while (InWorld && _carryingRevision == revision && Environment.TickCount64 < deadline)
        { PumpWorldMenu(); Thread.Sleep(5); }
        if (!InWorld) return;
        if (_carryingRevision == revision)
        { _speech.Say("Inventory did not respond.", SpeechPriority.Response); return; }

        string[] entries = [];
        IReadOnlyList<string> labels = [];
        int displayedRevision = _carryingRevision - 1;
        IReadOnlyList<string> Labels()
        {
            if (displayedRevision == _carryingRevision) return labels;
            displayedRevision = _carryingRevision;
            entries = CarryingList.Split(';', StringSplitOptions.RemoveEmptyEntries);
            return labels = entries.Length > 0 ? entries.Select(BagEntryLabel).ToArray() : ["Inventory is empty"];
        }
        _screens.BrowseInventory(Labels, (index, hand) =>
        {
            if ((uint)index >= (uint)entries.Length) { _speech.Say("Inventory is empty.", SpeechPriority.Response); return; }
            string item = entries[index].Split(',')[0];
            _link.SendPacket(Packets.Make(Protocol.TakeOut, ("item", item), ("hand", hand == InventoryHand.Left ? "left" : "right")), Protocol.ChannelEvent);
        }, PumpWorldMenu, () => InWorld);
    }

    /// <summary>Hand key: full hand stows; empty hand takes out — chosen
    /// from the bag menu. The server keeps the truth either way.</summary>
    private void HandMenu(int hand)
    {
        string which = hand == 0 ? "left" : "right";
        if (_screens.UsesNativeChoices)
        {
            int action = _screens.Choose($"{which[0].ToString().ToUpperInvariant() + which[1..]} hand",
                ["Hold something from the bag", "Put away the item", "Say what I am holding", "Throw the item"],
                PumpWorldMenu, keepOpen: () => InWorld);
            switch (action)
            {
                case 0:
                    string chosen = ChooseFromBag($"Choose an item for your {which} hand");
                    if (chosen.Length > 0)
                        _link.SendPacket(Packets.Make(Protocol.TakeOut, ("item", chosen), ("hand", which)), Protocol.ChannelEvent);
                    break;
                case 1: _link.SendPacket(Packets.Make(Protocol.Hand, ("hand", which)), Protocol.ChannelEvent); break;
                case 2: AskHands(hand == 0 ? GameKey.D1 : GameKey.D2); break;
                case 3: _link.SendPacket(Packets.Make(Protocol.Throw, ("hand", which)), Protocol.ChannelEvent); break;
            }
            return;
        }
        // Ask the server what the hand holds via the hands query.
        _link.SendPacket(Packets.Make(Protocol.Hand, ("query", "1")), Protocol.ChannelEvent);
        string item = ChooseFromBag($"Your {which} hand. Choose something to hold, or Escape to stow what is there.");
        if (item.Length == 0)
        {
            _link.SendPacket(Packets.Make(Protocol.Hand, ("hand", which)), Protocol.ChannelEvent);
            return;
        }
        _link.SendPacket(Packets.Make(Protocol.TakeOut, ("item", item), ("hand", which)), Protocol.ChannelEvent);
    }

    private void ReadCraftingBook(RecipeEntry[] book)
    {
        if (book.Length == 0) { _speech.Say("This world has no recipes yet.", SpeechPriority.Response); return; }
        if (!_screens.UsesNativeChoices)
        {
            _screens.RunForm(RecipeBook.CreateForm(book, _speech), PumpOnce);
            return;
        }
        var categories = book.Select(RecipeBook.CategoryOf).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        int group = 0;
        while (InWorld)
        {
            group = _screens.Choose("Crafting book categories", categories, PumpOnce, initialIndex: group, keepOpen: () => InWorld);
            if (group < 0) return;
            RecipeEntry[] entries = book.Where(r => RecipeBook.CategoryOf(r) == categories[group]).ToArray();
            int index = 0;
            while (InWorld)
            {
                index = _screens.Choose("Recipes", entries.Select(r => r.Name).ToList(), PumpOnce, initialIndex: index, keepOpen: () => InWorld);
                if (index < 0) break;
                var lines = RecipeBook.ReadingLines(entries[index]).Append("Back to recipes").ToList();
                int line = 0;
                while (InWorld)
                {
                    line = _screens.Choose("Recipe details. Browse each line in order.", lines, PumpOnce, initialIndex: line, keepOpen: () => InWorld);
                    if (line < 0 || line == lines.Count - 1) break;
                }
            }
        }
    }

    /// <summary>Flat menu over the bag's kinds; returns the kind id or "".</summary>
    private string ChooseFromBag(string intro)
    {
        CarryingList = "";
        _link.SendPacket(Packets.Make(Protocol.Inventory), Protocol.ChannelEvent);
        long deadline = Environment.TickCount64 + 2000;
        while (CarryingList.Length == 0 && Environment.TickCount64 < deadline) { PumpOnce(); Thread.Sleep(5); }
        if (CarryingList.Length == 0) { _speech.Say("You are carrying nothing.", SpeechPriority.Response); return ""; }
        var entries = CarryingList.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0) return "";
        if (_screens.UsesNativeChoices)
        {
            int chosen = _screens.Choose(intro, entries.Select(BagEntryLabel).ToList(), PumpWorldMenu, keepOpen: () => InWorld);
            return chosen >= 0 ? entries[chosen].Split(',')[0] : "";
        }
        int index = 0;
        SayBagEntry(entries[index], intro);
        while (true)
        {
            PumpOnce();
            if (BeaconsOn && _clock.TickCount - _lastBeaconTick >= 60)
            {
                _lastBeaconTick = _clock.TickCount;
                foreach (var (_, bx, by, bz) in RemotePositions())
                    _audio.PlayAtRendered(BeaconSound, bx, by, bz);
            }
            if (_screens.TryRead(out var input))
            {
                _speech.InterruptForInput();
                var key = input.Key;
                if (key == GameKey.Escape) return "";
                if (key == GameKey.Down) { index = (index + 1) % entries.Length; SayBagEntry(entries[index]); }
                if (key == GameKey.Up) { index = (index - 1 + entries.Length) % entries.Length; SayBagEntry(entries[index]); }
                if (key == GameKey.Enter) return entries[index].Split(',')[0];
            }
            else Thread.Sleep(5);
        }
    }

    private void SayBagEntry(string entry, string intro = "") => _speech.SayMenuOpening(intro, BagEntryLabel(entry));

    private string BagEntryLabel(string entry)
    {
        string[] f = entry.Split(',');
        string label = f.Length >= 4 ? f[3] : f[0];
        string count = f.Length >= 2 ? f[1] : "1";
        string weight = "";
        if (f.Length >= 3 && double.TryParse(f[2], System.Globalization.CultureInfo.InvariantCulture, out double kg) && kg > 0)
            weight = $", {Measure.SayWeight(kg, WeightUnits)} each";
        return $"{label} x {count}{weight}";
    }

    /// <summary>The bag: ask the server what you're carrying, show it
    /// as a flat menu, Enter drops one. The world keeps pumping.</summary>
    private void BagMenu()
    {
        CarryingList = "";
        _link.SendPacket(Packets.Make(Protocol.Inventory), Protocol.ChannelEvent);
        long deadline = Environment.TickCount64 + 2000;
        while (CarryingList.Length == 0 && Environment.TickCount64 < deadline) { PumpOnce(); Thread.Sleep(5); }
        if (CarryingList.Length == 0) { _speech.Say("You are carrying nothing.", SpeechPriority.Response); return; }

        var entries = CarryingList.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0) return;
        if (_screens.UsesNativeChoices)
        {
            int choice = _screens.Choose("Bag. Choose an item", entries.Select(BagEntryLabel).ToList(), PumpWorldMenu, keepOpen: () => InWorld);
            if (choice < 0) return;
            string kind = entries[choice].Split(',')[0];
            var actions = new List<string> { "Drop one" };
            if (kind == "mug") actions.Add("Set down filled mug");
            int action = _screens.Choose(BagEntryLabel(entries[choice]), actions, PumpWorldMenu, keepOpen: () => InWorld);
            if (action >= 0)
                _link.SendPacket(Packets.Make(Protocol.Drop, ("item", kind), ("fill_mug", action == 1)), Protocol.ChannelEvent);
            return;
        }
        int index = 0;
        SayBagEntry(entries[index], "Bag. Enter or Delete drops one. Shift Enter sets down a filled mug. Escape closes.");
        while (true)
        {
            PumpOnce();
            if (BeaconsOn && _clock.TickCount - _lastBeaconTick >= 60)
            {
                _lastBeaconTick = _clock.TickCount;
                foreach (var (_, bx, by, bz) in RemotePositions())
                    _audio.PlayAtRendered(BeaconSound, bx, by, bz);
            }
            if (_screens.TryRead(out var input))
            {
                _speech.InterruptForInput();
                var (key, shift) = (input.Key, input.Shift);
                if (key == GameKey.Escape) return;
                if (key == GameKey.Down) { index = (index + 1) % entries.Length; SayBagEntry(entries[index]); }
                if (key == GameKey.Up) { index = (index - 1 + entries.Length) % entries.Length; SayBagEntry(entries[index]); }
                if (key == GameKey.Enter || key == GameKey.Delete)
                {
                    string kind = entries[index].Split(',')[0];
                    _link.SendPacket(Packets.Make(Protocol.Drop, ("item", kind), ("fill_mug", kind == "mug" && key == GameKey.Enter && shift)), Protocol.ChannelEvent);
                    return;
                }
            }
            else Thread.Sleep(5);
        }
    }
}
