using System.Numerics;
using FmodAudio;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.World;

namespace OpenWorld.Backends;

/// <summary>
/// FMOD Core playback (via the FmodAudio managed wrapper) — the shipping
/// sound backend. FMOD does the things this game actually needs natively
/// and well: true 3D positioning with distance rolloff, per-channel
/// low-pass occlusion, channel groups for the mixer tree, and decoding
/// of the game's OGG assets. Our Spatializer still computes pan/gain/
/// cutoff: FMOD receives both the 3D position (for its own spatialisation
/// and future HRTF/geometry work) and the pan/gain/low-pass numbers, so
/// the sound the tests assert on is the sound FMOD is told to make, and
/// the occlusion character stays ours rather than a black box.
///
/// Units: FMOD works in metres, the world in 50 cm units; WorldAudio has
/// already converted by the time a position reaches this backend.
/// World convention (0 deg = +Y ahead, clockwise) maps to FMOD's
/// right-handed space as x = metres-east, y = up (from world z),
/// z = -north; the listener forward vector is built from facing.
///
/// FMOD's native binaries cannot be redistributed with the game (their
/// licence, not ours), so construction can fail: Available reports that,
/// Play returns null, and the client switches to the
/// stereo fallback and says so. Building a release places fmod.dll/libfmod.so beside the
/// executable (tools/build_fmod step arrives with the Phase 5 packer).
/// </summary>
public sealed class FmodBackend : IAudioBackend, IDisposable
{
    private FmodSystem _system;
    private bool _hasSystem;
    private readonly Dictionary<MixerCategory, ChannelGroup> _groups = new();
    private ChannelGroup? _master;

    public bool Available => _hasSystem;
    public string UnavailableReason { get; private set; } = "";
    public bool HrtfEnabled { get; set; }

    public FmodBackend(string? libraryDirectory = null)
    {
        try
        {
            if (!string.IsNullOrEmpty(libraryDirectory)) Fmod.SetLibraryLocation(libraryDirectory);
            _system = Fmod.CreateSystem();
            _hasSystem = true;
            _system.Init(512, InitFlags.Channel_Lowpass | InitFlags.Channel_DistanceFilter);
            // One metre per world-audio metre, inverse rolloff like the old pool.
            _system.Set3DSettings(1.0f, 1.0f, 1.0f);
            _master = _system.MasterChannelGroup!;
            // Mirror of MixerBank's tree, as FMOD groups: master -> world -> {sfx, ambience}, master -> {music, ui}.
            ChannelGroup world = _system.CreateChannelGroup("world")!;
            _master.AddGroup(world);
            ChannelGroup sfx = _system.CreateChannelGroup("sfx")!; world.AddGroup(sfx);
            ChannelGroup ambience = _system.CreateChannelGroup("ambience")!; world.AddGroup(ambience);
            ChannelGroup music = _system.CreateChannelGroup("music")!; _master.AddGroup(music);
            ChannelGroup ui = _system.CreateChannelGroup("ui")!; _master.AddGroup(ui);
            _groups[MixerCategory.Master] = _master;
            _groups[MixerCategory.World] = world;
            _groups[MixerCategory.Sfx] = sfx;
            _groups[MixerCategory.Ambience] = ambience;
            _groups[MixerCategory.Music] = music;
            _groups[MixerCategory.Ui] = ui;
        }
        catch (Exception ex)
        {
            if (_hasSystem)
            {
                try { _system.Close(); } catch (Exception) { }
                try { _system.Release(); } catch (Exception) { }
            }
            _hasSystem = false;
            UnavailableReason = ex.Message;
        }
    }

    public IAudioVoice? Play(string entry, MixerCategory category, bool loop)
    {
        if (!_hasSystem) return null;
        if (entry.StartsWith("pack:", StringComparison.Ordinal))
            return null; // vault streaming arrives with the Phase 5 pack cut-over; loose files until then
        try
        {
            bool positional = category != MixerCategory.Music;
            Mode mode = (positional ? Mode._3D | Mode._3D_InverseRolloff : Mode._2D) |
                        (loop ? Mode.Loop_Normal : Mode.Loop_Off);
            Sound sound = _system.CreateSound(entry, mode);
            if (positional) sound.Set3DMinMaxDistance(1.0f, 10_000.0f);
            ChannelGroup group = _groups.TryGetValue(category, out ChannelGroup? g) ? g : _master!;
            Channel channel = _system.PlaySound(sound, group, paused: false)!;
            return new FmodVoice(channel, sound);
        }
        catch (Exception)
        {
            return null; // an undecodable or missing file is silence for that sound, never a crash
        }
    }

    public void SetListener(ListenerPose pose)
    {
        if (!_hasSystem) return;
        double rad = WorldMath.ToRadians(pose.FacingDegrees);
        // World: 0 deg faces +Y (north), clockwise. FMOD: x east, y up, -z north when forward is (sin, 0, -cos)... built directly:
        var forward = new Vector3((float)Math.Sin(rad), 0f, -(float)Math.Cos(rad));
        var position = new Vector3(
            (float)WorldMath.ToMetres(pose.X), (float)WorldMath.ToMetres(pose.Z), -(float)WorldMath.ToMetres(pose.Y));
        try { _system.Set3DListenerAttributes(0, position, Vector3.Zero, forward, Vector3.UnitY); }
        catch (Exception) { }
    }

    public void Update() { if (!_hasSystem) return; try { _system.Update(); } catch (Exception) { } }

    public void Dispose()
    {
        if (!_hasSystem) return;
        try { _system.Close(); _system.Release(); } catch (Exception) { }
        _hasSystem = false;
    }
}

internal sealed class FmodVoice(Channel channel, Sound sound) : IAudioVoice
{
    private double _volumeDb;
    private bool _stopped;

    public bool IsPlaying
    {
        get { try { return !_stopped && channel.IsPlaying; } catch (Exception) { return false; } }
    }

    public long PositionMilliseconds
    {
        get { try { return channel.GetPosition(TimeUnit.MS); } catch (Exception) { return 0; } }
    }

    public void SeekMilliseconds(long position)
    {
        try { channel.SetPosition(TimeUnit.MS, (uint)Math.Max(0, position)); } catch (Exception) { }
    }

    public void SetVolumeDb(double db)
    {
        _volumeDb = db;
        ApplyVolume(0.0);
    }

    public void SetPitchRatio(double ratio)
    {
        try { channel.Pitch = (float)Math.Clamp(ratio, 0.25, 4.0); } catch (Exception) { }
    }

    public void SetSpatial(double pan, double gainDb, double cutoffHz)
    {
        try
        {
            channel.SetPan((float)Math.Clamp(pan, -1.0, 1.0));
            // FMOD's per-channel low-pass is a gain (1 = open, 0 = shut).
            // Map cutoff logarithmically, for the same reason WorldFilter
            // sweeps in octaves: equal steps should sound equal.
            double share = (Math.Log(Math.Max(cutoffHz, 20.0)) - Math.Log(300.0)) / (Math.Log(22000.0) - Math.Log(300.0));
            channel.LowPassGain = (float)Math.Clamp(share, 0.0, 1.0);
        }
        catch (Exception) { }
        ApplyVolume(gainDb);
    }

    private void ApplyVolume(double spatialGainDb)
    {
        double linear = Math.Pow(10.0, (_volumeDb + spatialGainDb) / 20.0);
        try { channel.Volume = (float)Math.Clamp(linear, 0.0, 1.0); } catch (Exception) { }
    }

    public void SetSourcePosition(double xMetres, double yMetres, double zMetres)
    {
        // World metres: x east, y north, z up -> FMOD x east, y up, -z north.
        var pos = new Vector3((float)xMetres, (float)zMetres, -(float)yMetres);
        try { channel.Set3DAttributes(pos, Vector3.Zero, default); } catch (Exception) { }
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        try { channel.Stop(); } catch (Exception) { }
        try { sound.Release(); } catch (Exception) { }
    }
}
