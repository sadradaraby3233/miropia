namespace OpenWorld.Client;

/// <summary>One press/release pair for a focused Ctrl+Down chord. Console
/// key-down establishes focus; subsequent polling can only release it.</summary>
internal sealed class WindowsDuckChord
{
    private nint _window;

    internal bool Begin(bool ctrlAndDown, nint window)
    {
        if (!ctrlAndDown || window == 0 || _window != 0) return false;
        _window = window;
        return true;
    }

    internal bool IsHeld => _window != 0;

    internal bool ReleaseIfNeeded(bool ctrlAndDown, nint window)
    {
        if (_window == 0 || (ctrlAndDown && window == _window)) return false;
        _window = 0;
        return true;
    }
}
