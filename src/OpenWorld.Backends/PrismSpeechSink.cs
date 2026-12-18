using OpenWorld.Engine.Audio;
using Refractor;

namespace OpenWorld.Backends;

/// <summary>
/// Speech through Prism (via the Refractor .NET bindings): one API over
/// NVDA, JAWS, ZoomText, SAPI and OneCore on Windows; VoiceOver and
/// AVSpeech on macOS; Orca and speech-dispatcher on Linux — plus braille
/// output, which the process-per-utterance sink could never do. CreateBest
/// picks the highest-priority backend that starts, so a player running a
/// screen reader hears the game in their own voice, rate and braille
/// display, and everyone else gets the system voice. That is the correct
/// default for an audio game and it is now a library call, not a chain
/// of fallbacks we maintain.
///
/// Prism backends are not thread-safe; every call here is serialised.
/// IsSpeaking is feature-checked because not every backend can answer
/// it (an unsupported query throws inside Prism, and a speech question
/// must never take the game down).
/// </summary>
public sealed class PrismSpeechSink : ISpeechSink, IDisposable
{
    private readonly Prism? _prism;
    private readonly Backend? _backend;
    private readonly object _gate = new();
    private readonly bool _canReportSpeaking;

    public bool Available => _backend is not null;
    public string BackendName { get; private set; } = "";

    public PrismSpeechSink()
    {
        try
        {
            _prism = new Prism();
            _backend = _prism.CreateBest();
            BackendName = _backend.Name;
            _canReportSpeaking = _backend.Supports(BackendFeatures.IsSpeaking);
        }
        catch (Exception)
        {
            _prism = null; _backend = null; _canReportSpeaking = false;
        }
    }

    public bool IsSpeaking
    {
        get
        {
            if (_backend is null || !_canReportSpeaking) return false;
            lock (_gate)
            {
                try { return _backend.IsSpeaking; } catch (Exception) { return false; }
            }
        }
    }

    public void Speak(string text, bool interrupt)
    {
        if (_backend is null) return;
        lock (_gate)
        {
            // Output = speech + braille together; success can mean only one
            // of them worked, which is still success for the player.
            try { _backend.Output(text, interrupt); }
            catch (Exception)
            {
                try { _backend.Speak(text, interrupt); } catch (Exception) { }
            }
        }
    }

    public void Stop()
    {
        if (_backend is null) return;
        lock (_gate) { try { _backend.Stop(); } catch (Exception) { } }
    }

    /// <summary>Prism if it starts, otherwise the process sink (which
    /// itself degrades to logged speech). Speech must never be the reason
    /// the game does not run.</summary>
    public static ISpeechSink CreateDefault(Action<string>? log = null)
    {
        var prism = new PrismSpeechSink();
        if (prism.Available)
        {
            log?.Invoke($"Speech: Prism backend '{prism.BackendName}'.");
            return prism;
        }
        prism.Dispose();
        log?.Invoke("Speech: Prism unavailable; falling back to system speech commands.");
        return ProcessSpeechSink.CreateDefault(log);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try { _backend?.Dispose(); } catch (Exception) { }
            try { _prism?.Dispose(); } catch (Exception) { }
        }
    }
}
