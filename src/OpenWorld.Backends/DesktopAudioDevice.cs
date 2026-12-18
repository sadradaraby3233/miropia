using OpenWorld.Engine.Audio;

namespace OpenWorld.Backends;

/// <summary>One desktop device for the lifetime of the client: OpenAL when it
/// can open an output device, otherwise SDL stereo, otherwise speech only.</summary>
public sealed class DesktopAudioDevice : IDisposable
{
    private readonly IDisposable? _device;
    public IAudioBackend Backend { get; }
    public string Name { get; }
    public string StartupMessage { get; }

    public DesktopAudioDevice(string soundRoot)
    {
        var primary = new OpenAlBackend(soundRoot);
        if (primary.Available)
        {
            Backend = primary;
            _device = primary;
            Name = "openal";
            StartupMessage = "Audio: OpenAL.";
            return;
        }
        string primaryError = primary.UnavailableReason;
        primary.Dispose();
        var secondary = new StereoBackend(soundRoot);
        if (secondary.Available)
        {
            Backend = secondary;
            _device = secondary;
            Name = "sdl-stereo";
            StartupMessage = $"OpenAL unavailable ({primaryError}); using SDL stereo sound (no HRTF).";
            return;
        }
        Backend = new SilentAudioBackend();
        Name = "silent";
        StartupMessage = $"OpenAL and SDL stereo audio are unavailable ({primaryError}; {secondary.UnavailableReason}); speech is still enabled.";
        secondary.Dispose();
    }

    public void Dispose() => _device?.Dispose();
}
