using NAudio.Wave;
using NVorbis;
using OpenWorld.Engine.Audio;

namespace OpenWorld.Backends;

/// <summary>Decodes loose stereo or mono world sounds and supplies mixed
/// interleaved stereo PCM. Decode on the session thread, render on the audio
/// thread; the caller stops the audio device before clearing the bank.</summary>
public sealed class StereoSampleBank
{
    public const int SampleRate = StereoMixer.OutputRate;
    private const int MaxClipSamples = 24 * 1024 * 1024;
    private readonly int _cacheBudgetSamples;
    private readonly StereoMixer _mixer = new();
    private readonly string _root;
    private readonly Dictionary<string, StereoClip> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();
    private int _cachedSamples;

    public StereoSampleBank(string root, int cacheBudgetSamples = 24 * 1024 * 1024)
    {
        _root = Path.GetFullPath(root.Length == 0 ? "." : root);
        _cacheBudgetSamples = Math.Max(0, cacheBudgetSamples);
    }

    public IAudioVoice? Play(string entry, MixerCategory category, bool loop)
    {
        if (entry.StartsWith("pack:", StringComparison.Ordinal)) return null;
        try
        {
            string? path = ResolveLoosePath(_root, entry);
            if (path is null) return null;
            if (!_cache.TryGetValue(path, out StereoClip? clip))
            {
                clip = Decode(path);
                if (clip is null) return null;
                while (_cachedSamples + clip.Samples.Length > _cacheBudgetSamples && _cacheOrder.TryDequeue(out string? key))
                {
                    if (_cache.Remove(key, out StereoClip? removed)) _cachedSamples -= removed.Samples.Length;
                }
                _cache.Add(path, clip);
                _cacheOrder.Enqueue(path);
                _cachedSamples += clip.Samples.Length;
            }
            return _mixer.Add(clip, loop);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        { return null; }
    }

    internal static string? ResolveLoosePath(string root, string entry)
    {
        if (entry.StartsWith("pack:", StringComparison.Ordinal)) return null;
        string path = Path.GetFullPath(Path.Combine(root, entry));
        string relative = Path.GetRelativePath(root, path);
        return Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? null : path;
    }

    internal static StereoClip? Decode(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".ogg":
                using (var vorbis = new VorbisReader(path)) return Read(vorbis.Channels, vorbis.SampleRate, vorbis.ReadSamples);
            case ".wav":
                using (var wav = new WaveFileReader(path))
                {
                    var pcm = wav.ToSampleProvider();
                    return Read(pcm.WaveFormat.Channels, pcm.WaveFormat.SampleRate, pcm.Read);
                }
            default: return null;
        }
    }

    private static StereoClip? Read(int channels, int rate, Func<float[], int, int, int> read)
    {
        if (channels is < 1 or > 2 || rate is < 8000 or > 192000) return null;
        var data = new List<float>();
        var buffer = new float[8192];
        int count;
        while ((count = read(buffer, 0, buffer.Length)) > 0)
        {
            if (count > MaxClipSamples - data.Count) return null;
            for (int i = 0; i < count; i++) data.Add(float.IsFinite(buffer[i]) ? Math.Clamp(buffer[i], -1, 1) : 0);
        }
        return data.Count >= channels && data.Count % channels == 0 ? new(data.ToArray(), channels, rate) : null;
    }

    public void Render(Span<float> output) => _mixer.Render(output);

    public void Clear()
    {
        _mixer.Clear();
        _cache.Clear();
        _cacheOrder.Clear();
        _cachedSamples = 0;
    }
}
