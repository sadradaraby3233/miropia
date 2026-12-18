using OpenWorld.Engine.Audio;
using OpenWorld.Engine.World;
using static OpenWorld.Backends.OpenAlNative;

namespace OpenWorld.Backends;

/// <summary>Primary desktop playback. Native positions use metres, while
/// WorldAudio controls distance gain, category mixing and wall muffling.</summary>
public sealed class OpenAlBackend : IAudioBackend, IDisposable
{
    private const int MaxVoices = 96, CacheBytes = 48 * 1024 * 1024;
    private readonly string _root;
    private readonly List<Voice> _voices = [];
    private readonly Dictionary<(string Path, bool Stereo), Clip> _clips = [];
    private long _used;
    private int _bytes;
    private nint _device, _context;
    private ResetDevice? _reset;
    private GenFilters? _genFilter;
    private DeleteFilters? _deleteFilter;
    private FilterInt? _filterInt;
    private FilterFloat? _filterFloat;
    public bool Available => _context != 0;
    public string UnavailableReason { get; private set; } = "";
    private bool _hrtf;

    public OpenAlBackend(string root)
    {
        _root = Path.GetFullPath(root.Length == 0 ? "." : root);
        try
        {
            _device = OpenDevice(0);
            if (_device == 0) { UnavailableReason = "no OpenAL output device"; return; }
            _context = CreateContext(_device, 0);
            if (_context == 0 || MakeCurrent(_context) == 0)
            { UnavailableReason = "could not activate the OpenAL context"; Dispose(); return; }
            DistanceModel(0); // WorldAudio already supplies the distance rolloff.
            SetListener(new(0, 0, 0, 0));
            if (DeviceHas(_device, "ALC_SOFT_HRTF") != 0)
            {
                _reset = Delegate<ResetDevice>(DeviceAddress(_device, "alcResetDeviceSOFT"));
                GetDeviceInt(_device, Hrtf, 1, out int enabled);
                _hrtf = enabled != 0;
            }
            if (DeviceHas(_device, "ALC_EXT_EFX") != 0)
            {
                _genFilter = Delegate<GenFilters>(Address("alGenFilters"));
                _deleteFilter = Delegate<DeleteFilters>(Address("alDeleteFilters"));
                _filterInt = Delegate<FilterInt>(Address("alFilteri"));
                _filterFloat = Delegate<FilterFloat>(Address("alFilterf"));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException)
        {
            UnavailableReason = ex.GetBaseException().Message;
            Dispose();
        }
    }

    public bool HrtfEnabled
    {
        get => _hrtf;
        set
        {
            if (!Available || _reset is null || value == _hrtf) return;
            if (_reset(_device, [Hrtf, value ? 1 : 0, 0]) == 0) return;
            GetDeviceInt(_device, Hrtf, 1, out int active);
            _hrtf = active != 0;
        }
    }

    public void SetListener(ListenerPose pose)
    {
        if (!Available) return;
        double rad = WorldMath.ToRadians(pose.FacingDegrees);
        SetListenerVector(Position, (float)WorldMath.ToMetres(pose.X), (float)WorldMath.ToMetres(pose.Z), -(float)WorldMath.ToMetres(pose.Y));
        SetListenerFloats(Orientation, [(float)Math.Sin(rad), 0, -(float)Math.Cos(rad), 0, 1, 0]);
    }

    public IAudioVoice? Play(string entry, MixerCategory category, bool loop)
    {
        if (!Available) return null;
        try
        {
            string? path = StereoSampleBank.ResolveLoosePath(_root, entry);
            if (path is null) return null;
            Update();
            if (_voices.Count >= MaxVoices)
            {
                Voice? oldest = _voices.Find(v => !v.Loop);
                if (oldest is null) return null;
                oldest.Stop();
            }
            bool stereo = category == MixerCategory.Music;
            var key = (path, stereo);
            if (!_clips.TryGetValue(key, out Clip? clip))
            {
                var decoded = StereoSampleBank.Decode(path);
                if (decoded is null) return null;
                int channels = stereo ? decoded.Channels : 1;
                var pcm = new short[decoded.Frames * channels];
                for (int i = 0; i < pcm.Length; i++)
                {
                    float value = channels == 1 && decoded.Channels == 2
                        ? (decoded.Samples[i * 2] + decoded.Samples[i * 2 + 1]) * 0.5f : decoded.Samples[i];
                    pcm[i] = (short)Math.Round(value * short.MaxValue);
                }
                int bytes = pcm.Length * sizeof(short);
                Trim(CacheBytes - bytes);
                if (_bytes + bytes > CacheBytes) return null;
                Error();
                NewBuffers(1, out uint name);
                if (Error() != 0 || name == 0) return null;
                BufferData(name, channels == 1 ? Mono16 : Stereo16, pcm, bytes, decoded.Rate);
                if (Error() != 0) { DeleteBuffers(1, in name); return null; }
                _clips.Add(key, clip = new(name, bytes, decoded.Frames, decoded.Rate, channels == 2));
                _bytes += bytes;
            }
            Error();
            NewSources(1, out uint source);
            if (Error() != 0 || source == 0) return null;
            SourceInt(source, OpenAlNative.Buffer, (int)clip.Name);
            SourceInt(source, Looping, loop ? 1 : 0);
            SourceInt(source, SourceRelative, 1);
            SourceVector(source, Position, 0, 0, -1);
            SourceFloat(source, RolloffFactor, 0);
            if (Error() != 0) { DeleteSources(1, in source); return null; }
            clip.Uses++;
            clip.LastUsed = ++_used;
            var voice = new Voice(this, source, clip, loop);
            _voices.Add(voice);
            return voice;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        { return null; }
    }

    private void Trim(int target)
    {
        while (_bytes > target)
        {
            var idle = _clips.Where(p => p.Value.Uses == 0).OrderBy(p => p.Value.LastUsed).FirstOrDefault();
            if (idle.Value is not { } clip) return;
            uint name = clip.Name;
            DeleteBuffers(1, in name);
            _clips.Remove(idle.Key);
            _bytes -= clip.Bytes;
        }
    }

    public void Update()
    {
        for (int i = _voices.Count - 1; i >= 0; i--)
            if (!_voices[i].IsPlaying) _voices[i].Stop();
    }

    public void Dispose()
    {
        if (_context != 0)
        {
            while (_voices.Count > 0) _voices[^1].Stop();
            Trim(0);
            MakeCurrent(0);
            DestroyContext(_context);
            _context = 0;
        }
        if (_device != 0) { CloseDevice(_device); _device = 0; }
        _hrtf = false;
    }

    private sealed class Clip(uint name, int bytes, int frames, int rate, bool stereo)
    {
        internal readonly uint Name = name;
        internal readonly int Bytes = bytes, Frames = frames, Rate = rate;
        internal readonly bool Stereo = stereo;
        internal int Uses;
        internal long LastUsed;
    }

    private sealed class Voice(OpenAlBackend owner, uint source, Clip clip, bool loop) : IAudioVoice
    {
        private uint _source = source, _filter;
        private bool _started, _positioned;
        private double _db, _spatialDb, _cutoff = Spatializer.MaxCutoffHz;
        internal bool Loop => loop;
        public bool IsPlaying
        {
            get
            {
                if (_source == 0) return false;
                if (!_started) return true;
                GetSourceInt(_source, SourceState, out int state);
                return state == Playing;
            }
        }
        public long PositionMilliseconds
        {
            get { if (_source == 0) return 0; GetSourceFloat(_source, SecOffset, out float seconds); return (long)(seconds * 1000); }
        }
        public void SeekMilliseconds(long position)
        {
            if (_source != 0) SourceFloat(_source, SecOffset, (float)Math.Clamp(position / 1000.0, 0, (clip.Frames - 1.0) / clip.Rate));
        }
        public void StartPlayback() { if (_source != 0 && !_started) { _started = true; OpenAlNative.Play(_source); } }
        public void SetVolumeDb(double db) { _db = Finite(db, -120, 24, -120); Volume(); }
        public void SetPitchRatio(double ratio)
        { if (_source != 0) SourceFloat(_source, Pitch, (float)Finite(ratio, 0.05, 8, 1)); }
        public void SetSourcePosition(double xMetres, double yMetres, double zMetres)
        {
            if (_source == 0 || clip.Stereo) return;
            if (!_positioned) { _positioned = true; SourceInt(_source, SourceRelative, 0); }
            SourceVector(_source, Position, (float)xMetres, (float)zMetres, -(float)yMetres);
        }
        public void SetSpatial(double pan, double gainDb, double cutoffHz)
        {
            if (_source == 0) return;
            _spatialDb = Finite(gainDb, -120, 24, -120);
            if (!_positioned && !clip.Stereo)
            {
                float x = (float)Finite(pan, -1, 1, 0);
                SourceVector(_source, Position, x, 0, -MathF.Sqrt(MathF.Max(0, 1 - x * x)));
            }
            Volume();
            cutoffHz = Finite(cutoffHz, 20, Spatializer.MaxCutoffHz, Spatializer.MaxCutoffHz);
            if (Math.Abs(cutoffHz - _cutoff) < 1) return;
            _cutoff = cutoffHz;
            if (cutoffHz >= Spatializer.MaxCutoffHz)
            {
                if (_filter != 0) SourceInt(_source, DirectFilter, 0);
                return;
            }
            if (owner._genFilter is null || owner._deleteFilter is null || owner._filterInt is null || owner._filterFloat is null) return;
            if (_filter == 0)
            {
                Error();
                owner._genFilter(1, out _filter);
                if (Error() != 0 || _filter == 0) { _filter = 0; return; }
                owner._filterInt(_filter, FilterType, LowPass);
                owner._filterFloat(_filter, LowPassGain, 1);
            }
            // EFX low-pass is a high-frequency shelf, not a brick-wall filter.
            // Map cutoff logarithmically to retain the wall's dullness cue.
            float high = (float)Math.Clamp(Math.Log(cutoffHz / 300) / Math.Log(Spatializer.MaxCutoffHz / 300), 0.01, 1);
            owner._filterFloat(_filter, LowPassGainHf, high);
            SourceInt(_source, DirectFilter, (int)_filter);
        }
        private void Volume()
        { if (_source != 0) SourceFloat(_source, Gain, (float)Math.Clamp(Math.Pow(10, (_db + _spatialDb) / 20), 0, 1)); }
        private static double Finite(double n, double min, double max, double otherwise) => double.IsFinite(n) ? Math.Clamp(n, min, max) : otherwise;
        public void Stop()
        {
            if (_source == 0) return;
            OpenAlNative.Stop(_source);
            DeleteSources(1, in _source);
            _source = 0;
            if (_filter != 0) { owner._deleteFilter?.Invoke(1, in _filter); _filter = 0; }
            clip.Uses--;
            owner._voices.Remove(this);
        }
    }
}
