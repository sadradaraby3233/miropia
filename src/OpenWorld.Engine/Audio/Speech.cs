namespace OpenWorld.Engine.Audio;

public enum SpeechPriority { Ambient = 0, Response = 1, Critical = 2 }
public enum Verbosity { Terse = 0, Normal = 1, Verbose = 2 }

/// <summary>A speech destination: screen reader, OS TTS, or a test recorder.
/// Platform implementations live in the client (Phase 2: Windows UI Automation /
/// SAPI, Linux speech-dispatcher, macOS NSSpeechSynthesizer) behind this seam,
/// the same seam the speech layer has always had.</summary>
public interface ISpeechSink
{
    bool IsSpeaking { get; }
    void Speak(string text, bool interrupt);
    void Stop();
}

/// <summary>Behaviour preserved from the previous engine (see MIGRATION.md). All speech in the
/// game leaves through here; gameplay code never talks to a sink directly.</summary>
public sealed class SpeechOutput
{
    public const int HistoryMax = 300;

    private readonly ISpeechSink _sink;
    private readonly List<string> _history = new();
    private long _trackedAmbient;

    public SpeechOutput(ISpeechSink sink) => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

    public Verbosity Verbosity { get; set; } = Verbosity.Normal;

    /// <summary>Optional filing hook for the review buffers. A delegate, not a hard reference, so screens that know
    /// nothing about buffers do not drag the review system in.</summary>
    public Action<string>? SpeechFiler { get; set; }

    /// <summary>Speak, subject to priority and verbosity. Returns true if spoken.</summary>
    public bool Say(string text, SpeechPriority priority = SpeechPriority.Response,
                    Verbosity minVerbosity = Verbosity.Terse)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (Verbosity < minVerbosity) return false;

        // Ambient speech never talks over an answer the player asked for.
        // Dropped, not queued: a zone name from four seconds ago is worse than silence.
        if (priority == SpeechPriority.Ambient && _sink.IsSpeaking) return false;

        // Anything at response level or above interrupts. Responsiveness
        // beats completeness of utterance.
        bool interrupt = priority > SpeechPriority.Ambient;

        _history.Add(text);
        if (_history.Count > HistoryMax) _history.RemoveAt(0);

        // Response-and-above is filed for review; ambient lines are filed by
        // whoever routed them, so filing here too would enter each one twice.
        if (SpeechFiler is not null && priority >= SpeechPriority.Response) SpeechFiler(text);

        _trackedAmbient = 0;
        _sink.Speak(text, interrupt);
        return true;
    }

    /// <summary>Speak a menu's opening context and current choice together.
    /// A second response would interrupt the first on a screen reader.</summary>
    public bool SayMenuOpening(string title, string choice)
    {
        title = title.TrimEnd();
        if (title.Length == 0) return Say(choice);
        if (choice.Length == 0) return Say(title);
        string separator = title[^1] is '.' or '?' or '!' or ':' ? " " : ". ";
        return Say(title + separator + choice);
    }

    /// <summary>Called the moment any key is pressed, before it is handled:
    /// a key press always interrupts speech — the player has moved on.</summary>
    public void InterruptForInput() { _trackedAmbient = 0; _sink.Stop(); }

    public void SayTrackedAmbient(long source, string text)
    {
        if (Say(text, SpeechPriority.Ambient)) _trackedAmbient = source;
    }

    public void StopTrackedAmbient(long source)
    {
        if (source == 0 || source != _trackedAmbient) return;
        _trackedAmbient = 0;
        _sink.Stop();
    }

    /// <summary>Newest first, for the review buffer. Speech is transient; a
    /// player who missed a chat line has no other way back to it.</summary>
    public IReadOnlyList<string> HistoryNewestFirst()
    {
        var newest = new List<string>(_history);
        newest.Reverse();
        return newest;
    }

    public int HistoryCount => _history.Count;
    public void ClearHistory() => _history.Clear();
}

/// <summary>Test/headless sink: records instead of speaking.</summary>
public sealed class RecordingSpeechSink : ISpeechSink
{
    public List<string> Spoken { get; } = new();
    public bool IsSpeaking { get; set; }
    public void Speak(string text, bool interrupt) => Spoken.Add(text);
    public void Stop() => IsSpeaking = false;
}
