using OpenWorld.Engine.Audio;

namespace OpenWorld.Client;

internal static class DesktopSpeechRouting
{
    // Screen readers can announce console writes themselves. Do not send
    // each utterance down both paths unless the player asks for both.
    internal static ISpeechSink Select(string[] args, Func<ISpeechSink> preferred, ISpeechSink console)
    {
        if (args.Contains("--text")) return console;
        ISpeechSink speech = preferred();
        if (speech is RecordingSpeechSink) return console; // no usable speech tool
        return args.Contains("--speech-and-text") ? new Tee(speech, console) : speech;
    }

    private sealed class Tee(ISpeechSink speech, ISpeechSink console) : ISpeechSink, IDisposable
    {
        public bool IsSpeaking => speech.IsSpeaking || console.IsSpeaking;
        public void Speak(string text, bool interrupt) { speech.Speak(text, interrupt); console.Speak(text, interrupt); }
        public void Stop() { speech.Stop(); console.Stop(); }
        public void Dispose() { if (speech is IDisposable owned) owned.Dispose(); }
    }
}
