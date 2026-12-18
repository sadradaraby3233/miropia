using OpenWorld.Engine.Audio;

namespace OpenWorld.Backends;

internal sealed record StereoClip(float[] Samples, int Channels, int Rate)
{
    public int Frames => Samples.Length / Channels;
}

// The game thread configures voices; the audio thread renders into a borrowed
// buffer. Keep decoding and allocation off the audio thread.
internal sealed class StereoMixer
{
    internal const int OutputRate = 48000;
    private const int VoiceLimit = 64;
    private readonly object _gate = new();
    private readonly List<Voice> _voices = new(VoiceLimit);

    public IAudioVoice? Add(StereoClip clip, bool loop)
    {
        lock (_gate)
        {
            _voices.RemoveAll(static v => !v.Active);
            if (_voices.Count == VoiceLimit)
            {
                int oldest = _voices.FindIndex(static v => !v.Loop);
                if (oldest < 0) return null;
                _voices[oldest].Active = false;
                _voices.RemoveAt(oldest);
            }
            var voice = new Voice(_gate, clip, loop);
            _voices.Add(voice);
            return voice;
        }
    }

    public void Render(Span<float> output)
    {
        output.Clear();
        lock (_gate)
        {
            foreach (Voice voice in _voices)
                if (voice.Active && voice.Ready) voice.Mix(output);
        }
        // One gain factor for both channels keeps direction intact on peaks.
        float peak = 0.95f;
        foreach (float value in output) peak = Math.Max(peak, Math.Abs(value));
        if (peak > 0.95f)
            for (int i = 0; i < output.Length; i++) output[i] *= 0.95f / peak;
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (Voice voice in _voices) voice.Active = false;
            _voices.Clear();
        }
    }

    private sealed class Voice(object gate, StereoClip clip, bool loop) : IAudioVoice
    {
        internal bool Active = true;
        internal bool Ready;
        internal bool Loop => loop;
        private double _frame, _pan, _volumeDb, _gainDb;
        private double _pitch = 1, _cutoff = Spatializer.MaxCutoffHz;
        private float _lastLeft, _lastRight;

        public bool IsPlaying { get { lock (gate) return Active; } }
        public long PositionMilliseconds { get { lock (gate) return (long)(_frame * 1000 / clip.Rate); } }
        public void StartPlayback() { lock (gate) Ready = true; }
        public void Stop() { lock (gate) Active = false; }
        public void SeekMilliseconds(long position)
        {
            lock (gate)
            {
                _frame = Math.Clamp(position * (clip.Rate / 1000.0), 0, clip.Frames - 1);
                _lastLeft = _lastRight = 0;
            }
        }
        public void SetVolumeDb(double db) { lock (gate) _volumeDb = Bounded(db, -120, 24, -120); }
        public void SetPitchRatio(double ratio) { lock (gate) _pitch = Bounded(ratio, 0.05, 8, 1); }
        public void SetSpatial(double pan, double gainDb, double cutoffHz)
        {
            lock (gate)
            {
                _pan = Bounded(pan, -1, 1, 0);
                _gainDb = Bounded(gainDb, -120, 24, -120);
                _cutoff = Bounded(cutoffHz, 20, Spatializer.MaxCutoffHz, Spatializer.MaxCutoffHz);
            }
        }
        private static double Bounded(double x, double min, double max, double fallback) =>
            double.IsNaN(x) ? fallback : Math.Clamp(x, min, max);

        internal void Mix(Span<float> output)
        {
            int channels = clip.Channels;
            bool mono = channels == 1;
            double step = clip.Rate * _pitch / OutputRate;
            double gain = 0.8 * Math.Pow(10, Math.Min(24, _volumeDb + _gainDb) / 20);
            float leftGain = (float)(gain * Math.Sqrt(mono ? (1 - _pan) * 0.5 : Math.Min(1, 1 - _pan)));
            float rightGain = (float)(gain * Math.Sqrt(mono ? (1 + _pan) * 0.5 : Math.Min(1, 1 + _pan)));
            float alpha = _cutoff >= Spatializer.MaxCutoffHz ? 1 : (float)(1 - Math.Exp(-2 * Math.PI * _cutoff / OutputRate));
            for (int i = 0; i + 1 < output.Length && Active; i += 2)
            {
                int frame = (int)_frame;
                int next = frame + 1 < clip.Frames ? frame + 1 : loop ? 0 : frame;
                float mix = (float)(_frame - frame);
                int a = frame * channels, b = next * channels;
                float left = clip.Samples[a] + (clip.Samples[b] - clip.Samples[a]) * mix;
                float right = mono ? left : clip.Samples[a + 1] + (clip.Samples[b + 1] - clip.Samples[a + 1]) * mix;
                _lastLeft += alpha * (left - _lastLeft);
                _lastRight += alpha * (right - _lastRight);
                output[i] += _lastLeft * leftGain;
                output[i + 1] += _lastRight * rightGain;
                _frame += step;
                if (_frame >= clip.Frames)
                {
                    if (loop) _frame %= clip.Frames;
                    else { _frame = clip.Frames; Active = false; }
                }
            }
        }
    }
}
