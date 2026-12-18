using Android.App;
using Android.OS;
using Android.Speech.Tts;
using OpenWorld.Engine.Audio;

namespace OpenWorld.AndroidApp;

/// <summary>Self-voice game events without taking over TalkBack navigation.</summary>
internal sealed class AndroidSpeech : Java.Lang.Object, TextToSpeech.IOnInitListener, ISpeechSink
{
    private readonly Activity _host;
    private readonly Action<string> _caption;
    private TextToSpeech? _tts;
    private string? _waiting;
    private volatile bool _speaking;
    private bool _ready, _closed, _audible;
    private int _id;
    public float Volume { get; set; } = 1;
    public bool IsSpeaking => _speaking;

    public AndroidSpeech(Activity host, Action<string> caption)
    {
        _host = host;
        _caption = caption;
        _tts = new TextToSpeech(host, this);
    }

    public void OnInit(OperationResult status)
    {
        // A failed initialization can be called during the TTS constructor.
        new Handler(Looper.MainLooper!).Post(() =>
        {
            if (_closed) return;
            _ready = status == OperationResult.Success;
            if (!_ready) { _caption("Text to speech is unavailable. Install or select a voice in Android settings."); return; }
            SpeakWaiting();
        });
    }

    public void Speak(string text, bool interrupt) => _host.RunOnUiThread(() =>
    {
        if (_closed) return;
        _caption(text);
        if (!_ready || !_audible) { _waiting = text; return; }
        SpeakNow(text, interrupt);
    });

    public void SetAudible(bool audible)
    {
        if (_closed || _audible == audible) return;
        _audible = audible;
        if (audible) SpeakWaiting();
        else { _id++; _speaking = false; _tts?.Stop(); }
    }

    private void SpeakWaiting()
    {
        if (!_ready || !_audible || _waiting is not { } pending) return;
        _waiting = null;
        SpeakNow(pending, true);
    }

    private void SpeakNow(string text, bool interrupt)
    {
        if (_tts is null) return;
        using var settings = new Bundle();
        settings.PutFloat(TextToSpeech.Engine.KeyParamVolume, Volume);
        string id = (++_id).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _speaking = _tts.Speak(text, interrupt ? QueueMode.Flush : QueueMode.Add, settings, id) == OperationResult.Success;
        if (_speaking) FollowSpeech(_id, 0);
    }

    private void FollowSpeech(int id, int checks)
    {
        new Handler(Looper.MainLooper!).PostDelayed(() =>
        {
            if (_closed || id != _id || _tts is null) return;
            _speaking = _tts.IsSpeaking || checks < 2;
            if (_speaking) FollowSpeech(id, checks + 1);
        }, 120);
    }

    public void Stop() => _host.RunOnUiThread(() => { _id++; _waiting = null; _speaking = false; _tts?.Stop(); });

    public void Close()
    {
        _closed = true;
        _waiting = null;
        _speaking = false;
        _tts?.Stop();
        _tts?.Shutdown();
        _tts?.Dispose();
        _tts = null;
    }
}
