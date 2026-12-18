using Android.Media;
using Android.OS;
using OpenWorld.Backends;
using OpenWorld.Engine.Audio;

namespace OpenWorld.AndroidApp;

/// <summary>Same decoder and stereo positions as desktop; AudioTrack owns the
/// device. A single blocking writer avoids high-rate calls from the UI thread.</summary>
internal sealed class AndroidStereo : IAudioBackend, IDisposable
{
    private readonly StereoSampleBank _bank;
    private readonly string _root;
    private readonly Func<bool> _audible;
    private readonly HandlerThread _musicThread;
    private readonly Handler _musicHandler;
    private readonly List<AndroidMusicVoice> _music = [];
    private readonly AudioTrack _track;
    private readonly Thread _writer;
    private volatile bool _stop;
    private volatile bool _available;
    public bool Available => _available;
    public bool HrtfEnabled { get => false; set { } }

    public AndroidStereo(string sounds, Func<bool> audible)
    {
        _audible = audible;
        _root = Path.GetFullPath(sounds);
        _bank = new(_root, cacheBudgetSamples: 12 * 1024 * 1024);
        int min = AudioTrack.GetMinBufferSize(StereoSampleBank.SampleRate, ChannelOut.Stereo, Encoding.PcmFloat);
        if (min <= 0) throw new InvalidOperationException("Android audio output is unavailable.");
        using var attributes = new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Game)!.SetContentType(AudioContentType.Music)!.Build();
        using var format = new AudioFormat.Builder()!.SetSampleRate(StereoSampleBank.SampleRate)!
            .SetEncoding(Encoding.PcmFloat)!.SetChannelMask(ChannelOut.Stereo)!.Build();
        _track = new AudioTrack(attributes!, format!, Math.Max(min, 8192), AudioTrackMode.Stream, 0);
        if (_track.State != AudioTrackState.Initialized) { _track.Dispose(); throw new InvalidOperationException("Android stereo could not start."); }
        _musicThread = new HandlerThread("Miropia music");
        _musicThread.Start();
        _musicHandler = new Handler(_musicThread.Looper!);
        _available = true;
        _writer = new Thread(Write) { IsBackground = true, Name = "Miropia stereo" };
        _writer.Start();
    }

    public IAudioVoice? Play(string entry, MixerCategory category, bool loop)
    {
        if (!Available || !loop && !_audible()) return null;
        if (category != MixerCategory.Music) return _bank.Play(entry, category, loop);
        if (entry.StartsWith("pack:", StringComparison.Ordinal)) return null;
        string full = Path.GetFullPath(Path.Combine(_root, entry));
        string relative = Path.GetRelativePath(_root, full);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || !File.Exists(full)) return null;
        _music.RemoveAll(v => !v.IsPlaying);
        var voice = new AndroidMusicVoice(_musicHandler, full, loop, _audible);
        _music.Add(voice);
        return voice;
    }

    private void Write()
    {
        float[] pcm = new float[1024];
        try
        {
            global::Android.OS.Process.SetThreadPriority(global::Android.OS.ThreadPriority.Audio);
            bool playing = false;
            while (!_stop)
            {
                if (!_audible())
                {
                    if (playing) { _track.Pause(); _track.Flush(); playing = false; }
                    Thread.Sleep(35);
                    continue;
                }
                if (!playing) { _track.Play(); playing = true; }
                _bank.Render(pcm);
                for (int at = 0; at < pcm.Length && !_stop;)
                {
                    int written = _track.Write(pcm, at, pcm.Length - at, WriteMode.Blocking);
                    if (written < 0) return;
                    if (written == 0) Thread.Sleep(2);
                    at += written;
                }
            }
        }
        catch (Java.Lang.IllegalStateException) { }
        finally { _available = false; }
    }

    public void Dispose()
    {
        _stop = true;
        foreach (var music in _music) music.Stop();
        _music.Clear();
        _musicThread.QuitSafely();
        _musicThread.Join();
        _musicHandler.Dispose();
        _musicThread.Dispose();
        _track.Pause(); // releases an in-flight blocking write
        _writer.Join();
        _track.Flush();
        _track.Release();
        _track.Dispose();
        _bank.Clear();
    }
}
