using System.Globalization;

namespace OpenWorld.Engine.Audio;

internal static class PackedFields
{
    public static string[] Split(string entry) => entry.Split(',');
    public static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    public static bool OptionalFinite(string[] fields, int index, double fallback, out double value)
    {
        value = fallback;
        return fields.Length <= index ||
            (double.TryParse(fields[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value));
    }
}

/// <summary>An axis-aligned box from the map, in world units.</summary>
public readonly record struct WorldBox(int MinX, int MaxX, int MinY, int MaxY, int MinZ, int MaxZ)
{
    public bool Contains(int x, int y, int z) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
    public static bool TryParse(string[] fields, out WorldBox box)
    {
        box = default;
        if (fields.Length < 6) return false;
        Span<int> values = stackalloc int[6];
        for (int i = 0; i < values.Length; i++)
            if (!int.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])) return false;
        if (values[0] > values[1] || values[2] > values[3] || values[4] > values[5]) return false;
        box = new WorldBox(values[0], values[1], values[2], values[3], values[4], values[5]);
        return true;
    }
}

/// <summary>Room tone and outdoor sound, by where you are standing. Each box
/// from the map is one looping voice: inside it the sound is around you, and
/// from outside it is heard from the nearest edge, so a room's tone reaches
/// its doorway. The boxes come from the map, sent on join; nothing is
/// authored in code.</summary>
public sealed class AmbiencePlayer
{
    private sealed record Box(WorldBox Bounds, string Logical, double Volume, int Slot);
    private readonly WorldAudio _audio;
    private readonly List<Box> _boxes = new();

    public AmbiencePlayer(WorldAudio audio) => _audio = audio;
    public int Count => _boxes.Count;

    public void Clear()
    {
        foreach (Box b in _boxes) _audio.Stop(b.Slot);
        _boxes.Clear();
    }

    /// <summary>Load "minx,maxx,miny,maxy,minz,maxz,logical,volume;...".</summary>
    public void Load(string packed)
    {
        Clear();
        if (string.IsNullOrEmpty(packed)) return;
        foreach (string entry in packed.Split(';'))
        {
            string[] f = PackedFields.Split(entry);
            if (f.Length < 7 || f[6].Length == 0 || !WorldBox.TryParse(f, out WorldBox bounds)) continue;
            string logical = f[6];
            if (!PackedFields.OptionalFinite(f, 7, 0.0, out double volume)) continue;
            static int Centre(int min, int max) => (int)(((long)min + max) / 2);
            int cx = Centre(bounds.MinX, bounds.MaxX), cy = Centre(bounds.MinY, bounds.MaxY), cz = Centre(bounds.MinZ, bounds.MaxZ);
            int slot = _audio.LoopAt(logical, cx, cy, cz, volume,
                cx - bounds.MinX, bounds.MaxX - cx, cy - bounds.MinY, bounds.MaxY - cy, cz - bounds.MinZ, bounds.MaxZ - cz);
            _boxes.Add(new Box(bounds, logical, volume, slot));
        }
    }

    /// <summary>The ambience around this point, if any.</summary>
    public string Inside(int x, int y, int z)
    {
        foreach (Box b in _boxes) if (b.Bounds.Contains(x, y, z)) return b.Logical;
        return "";
    }
}

/// <summary>The track under everything, and the zones that change it. One
/// track at a time with a "same track, still playing" short-circuit, and
/// bounded areas that swap it as you walk in and out — remembering where
/// each track had got to, so a town you left mid-verse carries on from
/// there. Music has no place in the world: it is one unpositioned voice on
/// the music mixer, unaffected by facing.</summary>
public sealed class MusicPlayer
{
    private sealed record Area(WorldBox Bounds, string Logical, double Volume, double Pitch);

    private readonly SoundLibrary _library;
    private readonly IAudioBackend _backend;
    private readonly MixerBank _mixers;
    private readonly List<Area> _areas = new();
    private readonly Dictionary<string, long> _marks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private IAudioVoice? _track;
    private string _groundLogical = "";
    private double _groundVolume, _groundPitch = 100.0;
    private double _appliedVolume = double.NaN, _appliedPitch = double.NaN;

    public MusicPlayer(SoundLibrary library, IAudioBackend backend, MixerBank mixers)
    { _library = library; _backend = backend; _mixers = mixers; }

    public string Current { get; private set; } = "";
    public bool Sounding => _track?.IsPlaying ?? false;
    public int AreaCount => _areas.Count;
    public bool Ready { get; private set; }
    /// <summary>Exposed so menu page-up/page-down can ride the music mixer
    /// through MixerBank rather than touching the track's own level.</summary>
    public IAudioVoice? TrackVoice => _track;

    public bool Play(string logical, double volumeDb = 0.0, double pitchPercent = 100.0)
    {
        if (logical.Length == 0) { Stop(); return false; }
        if (logical == Current && Sounding)
        {
            ApplyLevel(_track!, volumeDb, pitchPercent);
            return true;
        }
        RememberPosition();
        _track?.Stop(); _track = null; Current = "";
        // A map naming a track nobody recorded is silence, not an error —
        // and is asked about once, not once per iteration for ever.
        if (_missing.Contains(logical)) return false;
        string path = _library.Resolve(logical);
        IAudioVoice? voice = path.Length == 0 ? null : _backend.Play(path, MixerCategory.Music, loop: true);
        if (voice is null) { _missing.Add(logical); return false; }
        _track = voice;
        _appliedVolume = _appliedPitch = double.NaN;
        ApplyLevel(voice, volumeDb, pitchPercent);
        Current = logical;
        if (_marks.TryGetValue(logical, out long at) && at > 0) _track.SeekMilliseconds(at);
        _track.StartPlayback();
        return true;
    }

    private void ApplyLevel(IAudioVoice voice, double volumeDb, double pitchPercent)
    {
        double volume = volumeDb + _mixers.EffectiveDb(MixerCategory.Music);
        double pitch = pitchPercent / 100.0;
        if (volume != _appliedVolume)
        {
            voice.SetVolumeDb(volume);
            _appliedVolume = volume;
        }
        if (pitch != _appliedPitch)
        {
            voice.SetPitchRatio(pitch);
            _appliedPitch = pitch;
        }
    }

    public void Stop()
    {
        RememberPosition();
        _track?.Stop(); _track = null; Current = "";
    }

    private void RememberPosition()
    {
        if (Current.Length > 0 && _track is not null) _marks[Current] = _track.PositionMilliseconds;
    }

    /// <summary>Load the map's music: zones "box,logical,volume,pitch;..."
    /// and ground "logical,volume,pitch". Either may be empty.</summary>
    public void Load(string zones, string ground)
    {
        Clear();
        if (!string.IsNullOrEmpty(ground))
        {
            string[] g = PackedFields.Split(ground);
            if (TryLevels(g, 1, out double volume, out double pitch))
            {
                _groundLogical = g[0];
                _groundVolume = volume;
                _groundPitch = pitch;
            }
        }
        if (!string.IsNullOrEmpty(zones))
        {
            foreach (string entry in zones.Split(';'))
            {
                string[] f = PackedFields.Split(entry);
                if (f.Length < 7 || f[6].Length == 0 || !WorldBox.TryParse(f, out WorldBox bounds) ||
                    !TryLevels(f, 7, out double volume, out double pitch)) continue;
                _areas.Add(new Area(bounds, f[6], volume, pitch));
            }
        }
        Ready = true;
    }

    private static bool TryLevels(string[] fields, int index, out double volume, out double pitch)
    {
        bool volumeOk = PackedFields.OptionalFinite(fields, index, 0.0, out volume);
        bool pitchOk = PackedFields.OptionalFinite(fields, index + 1, 100.0, out pitch);
        return volumeOk && pitchOk && pitch > 0.0;
    }

    public void Clear()
    {
        Stop(); _areas.Clear();
        _groundLogical = ""; _groundVolume = 0.0; _groundPitch = 100.0;
        _marks.Clear(); _missing.Clear(); Ready = false;
    }

    /// <summary>Earlier areas win: a map lists specific before broad.</summary>
    public string TrackFor(int x, int y, int z)
    {
        foreach (Area a in _areas) if (a.Bounds.Contains(x, y, z)) return a.Logical;
        return _groundLogical;
    }

    /// <summary>Apply the most specific region, or the default outside it.
    /// Two adjacent regions may use one track with different levels.</summary>
    public void Update(int x, int y, int z)
    {
        if (!Ready) return;
        foreach (Area a in _areas)
            if (a.Bounds.Contains(x, y, z)) { Play(a.Logical, a.Volume, a.Pitch); return; }
        Play(_groundLogical, _groundVolume, _groundPitch);
    }
}

/// <summary>The world heard through your own body: a low-pass across
/// everything in the world (never music, never the interface) whose cutoff
/// sweeps logarithmically — in octaves, so the muffling comes on evenly
/// instead of nothing-nothing-everything. Falling closes it part way;
/// blacking out closes it almost entirely over five seconds.</summary>
public sealed class WorldFilter
{
    public const double OpenHz = 22000.0, ShutHz = 400.0;
    public const double Falling = 0.55, Blackout = 1.0;
    public const long FallTicks = 24, BlackoutTicks = 300, ClearTicks = 18;

    private double _perTick;
    public double Amount { get; private set; }
    public double Target { get; private set; }
    public bool Active => Amount > 0.001 || Target > 0.001;
    public double CutoffHz => OpenHz * Math.Pow(2.0, -Amount * Math.Log2(OpenHz / ShutHz));

    /// <summary>A deeper close always wins; a shallower one never
    /// interrupts it. Clearing is asked for explicitly.</summary>
    public void CloseTo(double to, long ticks)
    {
        if (to <= Target && Target > 0.0) return;
        Target = Math.Clamp(to, 0.0, 1.0);
        _perTick = ticks == 0 ? 1.0 : Math.Abs((Target - Amount) / ticks);
    }

    /// <summary>Straight there, no sweep. What hitting the ground does.</summary>
    public void SnapTo(double to) { Target = Amount = Math.Clamp(to, 0.0, 1.0); _perTick = 0.0; }

    public void Clear()
    {
        Target = 0.0;
        _perTick = Amount / ClearTicks;
        if (_perTick <= 0.0) _perTick = 1.0;
    }

    /// <summary>Advance the sweep, in ticks — so it animates at the same
    /// rate on every machine and can be asserted in a test.</summary>
    public void Step(long ticks)
    {
        for (long t = 0; t < ticks; t++)
        {
            if (Amount < Target) Amount = Math.Min(Amount + _perTick, Target);
            else if (Amount > Target) Amount = Math.Max(Amount - _perTick, Target);
            else break;
        }
    }

    public void Detach() { Amount = 0.0; Target = 0.0; _perTick = 0.0; }
}
