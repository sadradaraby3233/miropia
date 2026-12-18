using OpenWorld.Engine.World;

namespace OpenWorld.Engine.Audio;

/// <summary>One playing voice and everything needed to re-spatialise it
/// when the listener moves.</summary>
internal sealed class VoiceState
{
    public required IAudioVoice Voice;
    public required string Logical;
    public double X, Y, Z;            // metres (converted once, at entry)
    public bool Stationary;           // ui / own-body: no position
    public double BaseVolumeDb;
    public double PitchPercent = 100.0;
    public double Blockage;
    public double Pan;                // stationary voices only
    public (double MinX, double MaxX, double MinY, double MaxY, double MinZ, double MaxZ)? Box;
}

/// <summary>
/// Every positioned sound the client makes, through one voice registry.
/// Successor of the old pooled world-audio layer (provenance: MIGRATION.md).
///
/// Units rule, enforced here and nowhere else: public entry points take
/// whole world units and convert to metres on the way in. The one exception
/// is PlayAtRendered, for interpolated remote bodies whose position is
/// deliberately fractional metres — named apart rather than overloaded,
/// because the two differ by a factor of two and an overload once made
/// every other player sound half as far away as they really were.
/// </summary>
public sealed class WorldAudio
{
    private readonly SoundLibrary _library;
    private readonly IAudioBackend _backend;
    private readonly MixerBank _mixers;
    private readonly Dictionary<int, VoiceState> _voices = new();
    private readonly List<int> _deadVoices = new();
    private readonly List<string> _trace = new();
    private int _nextSlot = 1;
    private ListenerPose _listener = new(0, 0, 0, 0);

    public WorldAudio(SoundLibrary library, IAudioBackend backend, MixerBank mixers)
    {
        _library = library; _backend = backend; _mixers = mixers;
    }

    public MusicPlayer CreateMusicPlayer() => new(_library, _backend, _mixers);

    public bool Hrtf { get => _backend.HrtfEnabled; set => _backend.HrtfEnabled = value; }

    /// <summary>Last forty things that happened, for crash breadcrumbs: a
    /// native fault leaves nothing, so this is flushed to disk by the client.</summary>
    public IReadOnlyList<string> Trace => _trace;
    private void Note(string what) { _trace.Add(what); if (_trace.Count > 40) _trace.RemoveAt(0); }

    public void SetListener(int xUnits, int yUnits, int zUnits, double facingDegrees)
    {
        _listener = new ListenerPose(xUnits, yUnits, zUnits, facingDegrees);
        _backend.SetListener(_listener);
        foreach (VoiceState s in _voices.Values) Apply(s);
    }

    public bool Has(string logical) => _library.Has(logical);
    public IEnumerable<string> SoundNames() => _library.Names();

    /// <summary>Per-thing sounds fall back to the generic one: the server
    /// names "items/get/pan" without knowing what was recorded, and silence
    /// on a key that did something is the worst outcome.</summary>
    public string WithFallback(string logical)
    {
        if (logical.Length == 0 || Has(logical)) return logical;
        if (logical.StartsWith("items/get/", StringComparison.Ordinal)) return "items/get";
        if (logical.StartsWith("items/draw/", StringComparison.Ordinal)) return "items/draw";
        if (logical.StartsWith("walls/", StringComparison.Ordinal))
        {
            string bare = logical;
            while (bare.Length > 6 && char.IsDigit(bare[^1])) bare = bare[..^1];
            if (bare != logical && Has(bare)) return bare;
        }
        if (logical.StartsWith("tiles/", StringComparison.Ordinal) && (logical.EndsWith("/fall", StringComparison.Ordinal) || logical.EndsWith("/land", StringComparison.Ordinal))) return "player/land";
        return logical;
    }

    private string PathOf(string logical) => _library.Resolve(WithFallback(logical));

    /// <summary>A door's sound from its material: door1 opens with
    /// dooropen1; a door named heavy, with no such pair, plays heavy.</summary>
    public string DoorSound(string material, bool opened)
    {
        string digits = "";
        string stem = material;
        while (stem.Length > 0 && char.IsDigit(stem[^1])) { digits = stem[^1] + digits; stem = stem[..^1]; }
        string paired = $"doors/{stem}{(opened ? "open" : "close")}{digits}";
        if (Has(paired)) return paired;
        if (Has("doors/" + material)) return "doors/" + material;
        if (Has("doors/" + stem)) return "doors/" + stem;
        return Has($"doors/door{(opened ? "open" : "close")}1") ? $"doors/door{(opened ? "open" : "close")}1" : "doors/door1";
    }

    private void Apply(VoiceState s)
    {
        double effectiveDb = s.BaseVolumeDb + _mixers.EffectiveDb(MixerBank.Route(s.Logical));
        if (s.Stationary)
        {
            s.Voice.SetVolumeDb(effectiveDb);
            s.Voice.SetPitchRatio(s.PitchPercent / 100.0);
            s.Voice.SetSpatial(s.Pan, 0.0, Spatializer.MaxCutoffHz);
            return;
        }
        s.Voice.SetSourcePosition(s.X, s.Y, s.Z);
        // Box loops: inside the box the sound is around you; outside it is
        // heard from the nearest edge, so a room's tone reaches its doorway.
        double sx = s.X, sy = s.Y, sz = s.Z;
        if (s.Box is { } b)
        {
            sx = Math.Clamp(WorldMath.ToMetres(_listener.X), b.MinX, b.MaxX);
            sy = Math.Clamp(WorldMath.ToMetres(_listener.Y), b.MinY, b.MaxY);
            sz = Math.Clamp(WorldMath.ToMetres(_listener.Z), b.MinZ, b.MaxZ);
            // Convert the clamped point back to units for the spatializer.
            s.Voice.SetSourcePosition(sx, sy, sz);
            var r0 = Spatializer.Compute(WorldMath.ToUnits(sx), WorldMath.ToUnits(sy), WorldMath.ToUnits(sz), _listener, s.Blockage);
            s.Voice.SetVolumeDb(effectiveDb);
            s.Voice.SetPitchRatio(s.PitchPercent / 100.0);
            s.Voice.SetSpatial(r0.Pan, r0.GainDb, r0.CutoffHz);
            return;
        }
        var r = Spatializer.Compute(WorldMath.ToUnits(sx), WorldMath.ToUnits(sy), WorldMath.ToUnits(sz), _listener, s.Blockage);
        s.Voice.SetVolumeDb(effectiveDb);
        s.Voice.SetPitchRatio(s.PitchPercent / 100.0);
        s.Voice.SetSpatial(r.Pan, r.GainDb, r.CutoffHz);
    }

    private int Start(string logical, VoiceState state, bool loop)
    {
        Prune();
        string path = PathOf(logical);
        if (path.Length == 0) return -1;
        IAudioVoice? voice = _backend.Play(path, MixerBank.Route(logical), loop);
        if (voice is null) return -1;
        state.Voice = voice;
        int slot = _nextSlot++;
        _voices[slot] = state;
        Note($"{(loop ? "loop" : "play")} {logical}");
        Apply(state);
        voice.StartPlayback();
        return slot;
    }

    public int PlayAt(string logical, int xUnits, int yUnits, int zUnits,
                      double volumeDb = 0.0, double pitchPercent = 100.0, double blockage = 0.0) =>
        PlayAtRendered(logical, WorldMath.ToMetres(xUnits), WorldMath.ToMetres(yUnits), WorldMath.ToMetres(zUnits),
                       volumeDb, pitchPercent, blockage);

    public int PlayAtRendered(string logical, double xMetres, double yMetres, double zMetres,
                              double volumeDb = 0.0, double pitchPercent = 100.0, double blockage = 0.0) =>
        Start(logical, new VoiceState { Voice = null!, Logical = logical, X = xMetres, Y = yMetres, Z = zMetres,
                                        BaseVolumeDb = volumeDb, PitchPercent = pitchPercent, Blockage = blockage }, loop: false);

    /// <summary>A listener-centered cue, not a sound left at an old world tile.</summary>
    public int PlayHere(string logical, double volumeDb = 0.0) => PlayOwn(logical, volumeDb);

    /// <summary>Own body / interface: no position, optional pan and pitch.</summary>
    public int PlayUi(string logical, double volumeDb = 0.0, double pan = 0.0, double pitchPercent = 100.0) =>
        Start(logical, new VoiceState { Voice = null!, Logical = logical, Stationary = true,
                                        BaseVolumeDb = volumeDb, PitchPercent = pitchPercent, Pan = pan }, loop: false);
    public int PlayOwn(string logical, double volumeDb = 0.0, double pitchPercent = 100.0) =>
        PlayUi(logical, volumeDb, pitchPercent: pitchPercent);

    /// <summary>A loop at a point, or filling a box (ranges in world units
    /// on each side of the centre).</summary>
    public int LoopAt(string logical, int xUnits, int yUnits, int zUnits, double volumeDb = 0.0,
                      int left = 0, int right = 0, int back = 0, int forward = 0, int below = 0, int above = 0)
    {
        var state = new VoiceState { Voice = null!, Logical = logical,
            X = WorldMath.ToMetres(xUnits), Y = WorldMath.ToMetres(yUnits), Z = WorldMath.ToMetres(zUnits),
            BaseVolumeDb = volumeDb };
        if (left > 0 || right > 0 || back > 0 || forward > 0 || below > 0 || above > 0)
            state.Box = (WorldMath.ToMetres(xUnits - left), WorldMath.ToMetres(xUnits + right),
                         WorldMath.ToMetres(yUnits - back), WorldMath.ToMetres(yUnits + forward),
                         WorldMath.ToMetres(zUnits - below), WorldMath.ToMetres(zUnits + above));
        return Start(logical, state, loop: true);
    }

    /// <summary>A loop with no position: it moves with you.</summary>
    public int LoopHere(string logical, double volumeDb = 0.0, double pitchPercent = 100.0) =>
        Start(logical, new VoiceState { Voice = null!, Logical = logical, Stationary = true,
                                        BaseVolumeDb = volumeDb, PitchPercent = pitchPercent }, loop: true);

    public void MoveLoop(int slot, int xUnits, int yUnits, int zUnits)
    {
        if (!_voices.TryGetValue(slot, out VoiceState? s)) return;
        s.X = WorldMath.ToMetres(xUnits); s.Y = WorldMath.ToMetres(yUnits); s.Z = WorldMath.ToMetres(zUnits);
        Apply(s);
    }

    /// <summary>Re-muffle a loop (a fire heard from behind a new wall). The
    /// old layer restarted the loop past a 0.15 change; here the filter is a
    /// voice parameter, so it simply moves — no click, no restart.</summary>
    public void SetBlockage(int slot, double blockage)
    {
        if (!_voices.TryGetValue(slot, out VoiceState? s)) return;
        s.Blockage = Math.Clamp(blockage, 0.0, 1.0);
        Apply(s);
    }

    public void SetLoop(int slot, double volumeDb, double pitchPercent = 100.0)
    {
        if (!_voices.TryGetValue(slot, out VoiceState? s)) return;
        s.BaseVolumeDb = volumeDb; s.PitchPercent = pitchPercent;
        Apply(s);
    }

    public bool Playing(int slot) => _voices.TryGetValue(slot, out VoiceState? s) && s.Voice.IsPlaying;

    public void Stop(int slot)
    {
        if (slot < 0) return;
        if (_voices.Remove(slot, out VoiceState? s)) { s.Voice.Stop(); Note($"stop slot {slot}"); }
    }

    public void StopAll()
    {
        foreach (VoiceState s in _voices.Values) s.Voice.Stop();
        _voices.Clear();
    }

    /// <summary>Service the output device and release finished sounds.</summary>
    public void Pump()
    {
        _backend.Update();
        Prune();
    }

    /// <summary>Release finished one-shots, including their backend resources.</summary>
    public void Prune()
    {
        _deadVoices.Clear();
        foreach (var (slot, s) in _voices) if (!s.Voice.IsPlaying) _deadVoices.Add(slot);
        foreach (int slot in _deadVoices) Stop(slot);
    }
}
