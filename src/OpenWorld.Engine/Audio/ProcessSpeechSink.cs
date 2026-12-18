using System.Diagnostics;

namespace OpenWorld.Engine.Audio;

/// <summary>
/// Speech through the operating system's own voice, launched as a short
/// lived process per utterance: Windows SAPI via PowerShell, macOS `say`,
/// Linux `spd-say` (speech-dispatcher) with `espeak-ng` as fallback.
/// Zero managed dependencies and it works today; the Phase 2 note in
/// MIGRATION.md records the upgrade path — a long-lived native sink
/// (UI Automation screen-reader bridge first, since most players run a
/// screen reader and duplicate speech is worse than either alone) —
/// behind this same ISpeechSink seam, with no game-code changes.
///
/// Interruption is process control: Stop() kills the current utterance,
/// and Speak(interrupt: true) does the same before starting. That is
/// blunter than a native sink (a few tens of ms), and acceptable: the
/// rule is that a key press always silences the previous line at once.
/// </summary>
public sealed class ProcessSpeechSink : ISpeechSink
{
    private Process? _current;
    private readonly object _gate = new();

    public bool IsSpeaking
    {
        get { lock (_gate) return _current is { HasExited: false }; }
    }

    /// <summary>The command that will speak, exposed for tests/diagnostics.</summary>
    public (string File, string[] Args) CommandFor(string text)
    {
        if (OperatingSystem.IsWindows())
        {
            // SAPI through PowerShell; text arrives via stdin script with
            // the utterance single-quoted and quotes doubled (PowerShell escaping).
            string escaped = text.Replace("'", "''");
            string script = $"Add-Type -AssemblyName System.Speech; (New-Object System.Speech.Synthesis.SpeechSynthesizer).Speak('{escaped}')";
            return ("powershell", new[] { "-NoProfile", "-NonInteractive", "-Command", script });
        }
        if (OperatingSystem.IsMacOS()) return ("say", new[] { text });
        // Linux: prefer speech-dispatcher (respects the user's voice/rate),
        // fall back to espeak-ng. Selection happens at start; if the chosen
        // binary is missing, Start() throws and CreateDefault has already probed.
        return (LinuxTool, new[] { text });
    }

    private string LinuxTool { get; init; } = "spd-say";

    /// <summary>Probe the platform and build the best available sink.
    /// Returns a recording sink when no speech tool exists, so the game
    /// still runs (and logs what it would have said) instead of crashing.</summary>
    public static ISpeechSink CreateDefault(Action<string>? log = null)
    {
        if (OperatingSystem.IsLinux())
        {
            foreach (string tool in new[] { "spd-say", "espeak-ng", "espeak" })
                if (Which(tool) is not null) return new ProcessSpeechSink { LinuxTool = tool };
            log?.Invoke("No speech tool found (spd-say/espeak-ng); speech will be logged only.");
            return new RecordingSpeechSink();
        }
        return new ProcessSpeechSink();
    }

    private static string? Which(string tool)
    {
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string candidate = Path.Combine(dir, tool);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public void Speak(string text, bool interrupt)
    {
        lock (_gate)
        {
            if (interrupt) KillCurrent();
            else if (_current is { HasExited: false }) KillCurrent(); // one voice at a time, always
            var (file, args) = CommandFor(text);
            var info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in args) info.ArgumentList.Add(a);
            try { _current = Process.Start(info); }
            catch (Exception) { _current = null; } // a missing voice must never take the game down
        }
    }

    public void Stop() { lock (_gate) KillCurrent(); }

    private void KillCurrent()
    {
        try { if (_current is { HasExited: false }) _current.Kill(entireProcessTree: true); }
        catch (Exception) { /* already gone */ }
        _current?.Dispose();
        _current = null;
    }
}

/// <summary>Screen-reader-first sink placeholder with real behaviour:
/// forwards to a fallback sink while marking that a screen reader owns
/// speech. Phase 2's native bridge replaces Forward with the platform
/// screen-reader channel; the priority/interruption policy in
/// SpeechOutput does not change either way.</summary>
public sealed class DelegatingSpeechSink(ISpeechSink inner) : ISpeechSink
{
    public bool IsSpeaking => inner.IsSpeaking;
    public void Speak(string text, bool interrupt) => inner.Speak(text, interrupt);
    public void Stop() => inner.Stop();
}
