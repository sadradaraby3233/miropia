namespace OpenWorld.Engine.Input;

/// <summary>Local walking feedback follows footfall cadence, not the host's
/// keyboard repeat rate. Movement intent itself is sent independently.</summary>
public sealed class FootstepCadence
{
    private long? _last;

    public bool ShouldPlay(long nowMilliseconds, bool running)
    {
        // A brisk walk has at most about 2.9 cues per second. The game
        // tops out at a jog, so even running does not need more than 3.5.
        int interval = running ? 285 : 350;
        if (_last is { } last && nowMilliseconds >= last && nowMilliseconds - last < interval) return false;
        _last = nowMilliseconds;
        return true;
    }
}
