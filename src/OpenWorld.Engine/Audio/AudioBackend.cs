namespace OpenWorld.Engine.Audio;

/// <summary>Playback parameters a voice accepts every frame. Pitch is a
/// ratio (1.0 = original); game code speaks in percent and converts at the
/// boundary, because percent is what the tuning constants were written in.</summary>
public interface IAudioVoice
{
    bool IsPlaying { get; }
    long PositionMilliseconds { get; }
    void SeekMilliseconds(long position);
    void SetVolumeDb(double db);
    void SetPitchRatio(double ratio);
    /// <summary>Pan -1..1, extra gain in dB, low-pass cutoff in Hz.</summary>
    void SetSpatial(double pan, double gainDb, double cutoffHz);
    /// <summary>Source position in metres, for backends with true 3D
    /// (FMOD). Pan-based backends may ignore it; the pan above always
    /// carries the same information in stereo form.</summary>
    void SetSourcePosition(double xMetres, double yMetres, double zMetres) { }
    /// <summary>Start a voice after the caller has configured its initial parameters.</summary>
    void StartPlayback() { }
    void Stop();
}

/// <summary>
/// The audio device seam. The engine (WorldAudio, MusicPlayer, ...) never
/// touches a device API: it resolves logical names, computes stereo
/// parameters with Spatializer, and hands entries to this backend.
/// Implementations: FMOD via OpenWorld.Backends (the shipping backend),
/// the software stereo backend, and RecordingAudioBackend for tests. Entry is
/// a resolved path, or "pack:name" for a vault entry (Phase 5).
/// </summary>
public interface IAudioBackend
{
    bool HrtfEnabled { get; set; }
    IAudioVoice? Play(string entry, MixerCategory category, bool loop);
    /// <summary>Listener position/facing in world units, for true-3D
    /// backends. Called whenever the listener moves.</summary>
    void SetListener(ListenerPose pose) { }
    /// <summary>Per-iteration pump for backends that need one (FMOD's
    /// system update). Called by the client loop; harmless otherwise.</summary>
    void Update() { }
}

/// <summary>A voice that records every call. Tests assert on the calls;
/// headless clients use it to prove what would have been heard.</summary>
public sealed class RecordingVoice : IAudioVoice
{
    public bool IsPlaying { get; private set; } = true;
    public long PositionMilliseconds { get; set; }
    public double VolumeDb { get; private set; }
    public double PitchRatio { get; private set; } = 1.0;
    public double Pan { get; private set; }
    public double GainDb { get; private set; }
    public double CutoffHz { get; private set; } = Spatializer.MaxCutoffHz;
    public (double X, double Y, double Z) SourcePosition { get; private set; }
    public void SeekMilliseconds(long position) => PositionMilliseconds = position;
    public void SetVolumeDb(double db) => VolumeDb = db;
    public void SetPitchRatio(double ratio) => PitchRatio = ratio;
    public void SetSpatial(double pan, double gainDb, double cutoffHz) { Pan = pan; GainDb = gainDb; CutoffHz = cutoffHz; }
    public void SetSourcePosition(double xMetres, double yMetres, double zMetres) => SourcePosition = (xMetres, yMetres, zMetres);
    public void Stop() => IsPlaying = false;
}

/// <summary>Silent device for clients that could not open any audio output.</summary>
public sealed class SilentAudioBackend : IAudioBackend
{
    public bool HrtfEnabled { get => false; set { } }
    public IAudioVoice? Play(string entry, MixerCategory category, bool loop) => null;
}

public sealed class RecordingAudioBackend : IAudioBackend
{
    public sealed record Started(string Entry, MixerCategory Category, bool Loop, RecordingVoice Voice);
    public List<Started> StartedSounds { get; } = new();
    public bool HrtfEnabled { get; set; }
    public int Updates { get; private set; }
    public void Update() => Updates++;
    public ListenerPose Listener { get; private set; }
    /// <summary>Entries this backend pretends do not exist (missing-file tests).</summary>
    public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);

    public IAudioVoice? Play(string entry, MixerCategory category, bool loop)
    {
        if (Missing.Contains(entry)) return null;
        var voice = new RecordingVoice();
        StartedSounds.Add(new Started(entry, category, loop, voice));
        return voice;
    }

    public void SetListener(ListenerPose pose) => Listener = pose;
}
