using System.Globalization;

namespace OpenWorld.Engine.Audio;

/// <summary>What a fire sounds like, derived from the list of fires alight
/// rather than from lit/out events: an event you were out of range for is
/// an event you never get, but a list is simply true — which is what makes
/// a fire lit an hour ago sound right to somebody who has just walked up.</summary>
public sealed class FireAudio
{
    public const double BurnVolumeDb = -3.0, LowVolumeDb = -8.0;

    private sealed class HeardFire
    {
        public required ulong Id;
        public int X, Y, Z;
        public string Stage = "burn";
        public int Slot = -1;
        public double Blocked;
    }

    private readonly WorldAudio _audio;
    private readonly List<HeardFire> _known = new();
    public FireAudio(WorldAudio audio) => _audio = audio;
    public int Count => _known.Count;

    private static string LoopFor(string stage) => stage == "low" ? "fire/low" : "fire/loop";
    private static double VolumeFor(string stage) => stage == "low" ? LowVolumeDb : BurnVolumeDb;

    private void StartLoop(HeardFire f)
    {
        f.Slot = _audio.LoopAt(LoopFor(f.Stage), f.X, f.Y, f.Z, VolumeFor(f.Stage));
        _audio.SetBlockage(f.Slot, f.Blocked);
    }

    public void Clear()
    {
        foreach (HeardFire f in _known) _audio.Stop(f.Slot);
        _known.Clear();
    }

    /// <summary>"id,x,y,z,state[,blocked];..." — everything alight, as the
    /// server last said. An empty string is a world with no fires, which is
    /// a real answer: stop loops that went out or fell out of range. The
    /// server routes ignition and burnout cues separately.</summary>
    public void Update(string packed)
    {
        var stillHere = new HashSet<ulong>();
        if (!string.IsNullOrEmpty(packed))
        {
            foreach (string entry in packed.Split(';'))
            {
                string[] f = PackedFields.Split(entry);
                if (f.Length < 5 ||
                    !ulong.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ||
                    !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
                    !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ||
                    !int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int z)) continue;
                string stage = f[4];
                if (stage is not ("burn" or "low")) continue;
                double blocked = 0.0;
                if (f.Length > 5 && (!double.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out blocked) || !double.IsFinite(blocked))) continue;
                if (!stillHere.Add(id)) continue;

                HeardFire? have = _known.Find(k => k.Id == id);
                if (have is null)
                {
                    var fresh = new HeardFire { Id = id, X = x, Y = y, Z = z, Stage = stage, Blocked = blocked };
                    StartLoop(fresh);
                    _known.Add(fresh);
                    continue;
                }
                have.X = x; have.Y = y; have.Z = z;
                // The filter is now a voice parameter, not a loop restart:
                // walking behind a wall just moves it, with no click.
                if (Math.Abs(have.Blocked - blocked) > 0.001) { have.Blocked = blocked; _audio.SetBlockage(have.Slot, blocked); }
                if (have.Stage == stage) { _audio.MoveLoop(have.Slot, x, y, z); continue; }
                if (stage == "low") _audio.PlayAt("fire/settle", x, y, z, blockage: blocked);
                have.Stage = stage;
                _audio.Stop(have.Slot);
                StartLoop(have);
            }
        }
        for (int i = _known.Count - 1; i >= 0; i--)
        {
            HeardFire f = _known[i];
            if (stillHere.Contains(f.Id)) continue;
            _audio.Stop(f.Slot);
            _known.RemoveAt(i);
        }
    }
}

[Flags]
public enum VehicleEvent { None = 0, Drive = 1 << 0, Brake = 1 << 1, Crash = 1 << 2, Started = 1 << 3, Stopped = 1 << 4, Thrown = 1 << 5 }

/// <summary>What riding sounds like: one movement loop pitched by speed
/// (the pitch glides; a pitch that steps is the tell that a vehicle is
/// faked), a coast loop over the top when freewheeling, one-shots for
/// pedal/brake/crash, and the radar — a tone that repeats faster, louder
/// and higher as the wall ahead closes, and stops the moment nothing is
/// in front of you. The distance comes from the server; the client holds
/// no copy of the map's walls and does not invent this number.</summary>
public sealed class BikeAudio
{
    public const double MoveQuietDb = -9.0, MoveLoudDb = -3.0, PitchGlide = 0.12;
    public const long RadarSlowestTicks = 40, RadarFastestTicks = 10;
    public const double RadarQuietDb = -22.0, RadarLoudDb = -6.0, RadarLowPitch = 85.0, RadarHighPitch = 130.0;
    public const double MinSpeed = 0.05, MaxSpeed = 15.0, RadarRangeMetres = 12.0;

    private readonly WorldAudio _audio;
    private int _moveLoop = -1, _coast = -1;
    private string _surface = "";
    private double _speedNow;
    private long _nextPing; // 0 = due now, so the first tone sounds the instant a wall enters range

    public BikeAudio(WorldAudio audio) => _audio = audio;
    public bool Playing { get; private set; }
    public double CurrentPitch { get; private set; }

    public void Update(bool riding, double speed, bool pedalling, VehicleEvent events,
                       string surface = "concrete", string kind = "bike", double topSpeed = MaxSpeed)
    {
        string folder = "vehicles/" + (kind.Length == 0 ? "bike" : kind);
        if (riding && !Playing)
        {
            Playing = true; CurrentPitch = 0.7; _surface = surface;
            _audio.PlayOwn(folder + "/draw");
        }
        else if (riding && Playing && surface != _surface)
        {
            _surface = surface;
            _audio.PlayOwn(folder + "/changetile", -6.0);
        }
        if ((events & VehicleEvent.Drive) != 0) _audio.PlayOwn(folder + "/pedal", 3.0);
        if ((events & VehicleEvent.Brake) != 0) _audio.PlayOwn(folder + "/brake");
        if ((events & VehicleEvent.Crash) != 0) _audio.PlayOwn(folder + "/crash");
        if ((events & VehicleEvent.Thrown) != 0) _audio.PlayOwn("player/fall");
        if (!riding && Playing) { Stop(); return; }
        if (!Playing) return;

        _speedNow = speed;
        double target = 0.7 + speed / topSpeed * 0.8;
        CurrentPitch += (target - CurrentPitch) * PitchGlide;

        // The loop exists only while the wheels are turning: a bike stopped
        // at the kerb is silent rather than idling.
        bool moving = speed > MinSpeed;
        double loudness = MoveQuietDb + speed / topSpeed * (MoveLoudDb - MoveQuietDb);
        if (moving && _moveLoop < 0) _moveLoop = _audio.LoopHere(folder + "/bikemove", loudness, CurrentPitch * 100.0);
        else if (!moving && _moveLoop >= 0) { _audio.Stop(_moveLoop); _moveLoop = -1; }
        if (_moveLoop >= 0) _audio.SetLoop(_moveLoop, loudness, CurrentPitch * 100.0);

        // Freewheeling is heard over the movement, not instead of it.
        bool wantCoast = moving && !pedalling;
        if (wantCoast && _coast < 0) _coast = _audio.LoopHere(folder + "/coast", -8.0);
        else if (!wantCoast && _coast >= 0) { _audio.Stop(_coast); _coast = -1; }
    }

    /// <summary>clearMetres: distance to whatever is ahead, or -1 for
    /// nothing in range. Silent when standing still.</summary>
    public void Radar(bool riding, double clearMetres, long tick)
    {
        if (!riding || clearMetres < 0.0 || _speedNow <= MinSpeed) { _nextPing = 0; return; }
        double share = Math.Clamp(clearMetres / RadarRangeMetres, 0.0, 1.0);
        if (_nextPing != 0 && tick < _nextPing) return;
        _nextPing = tick + (long)(RadarFastestTicks + share * (RadarSlowestTicks - RadarFastestTicks));
        double closeness = 1.0 - share;
        _audio.PlayUi("ui/radar_wall",
            RadarQuietDb + closeness * (RadarLoudDb - RadarQuietDb), 0.0,
            RadarLowPitch + closeness * (RadarHighPitch - RadarLowPitch));
    }

    public void Stop()
    {
        Playing = false; _speedNow = 0.0; _nextPing = 0;
        _audio.Stop(_moveLoop); _moveLoop = -1;
        _audio.Stop(_coast); _coast = -1;
    }
}
