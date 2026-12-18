namespace OpenWorld.Engine.Input;

public enum GameKey
{
    None, Up, Down, Left, Right, Enter, Escape, Space, PageUp, PageDown,
    Tab, Backspace, Delete, Home, End,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Slash, Comma, Period, Minus, Equals, LeftBracket, RightBracket, Semicolon, Quote, Backslash,
    Control, Shift, Alt
}

/// <summary>One iteration's keyboard state, as a snapshot. Backends fill a
/// fresh snapshot per iteration (console ReadKey accumulation today, a
/// native polled backend later); routing consumes the snapshot, never the
/// device, which is what makes the modifier rule below testable.</summary>
public sealed class KeyboardSnapshot
{
    public HashSet<GameKey> Pressed { get; } = new();  // went down this iteration
    public HashSet<GameKey> Held { get; } = new();
    public bool ControlDown => Held.Contains(GameKey.Control);
    public bool ShiftDown => Held.Contains(GameKey.Shift);
    public bool AltDown => Held.Contains(GameKey.Alt);
    public bool AnyModifier => ControlDown || ShiftDown || AltDown;
}

/// <summary>Scripted keyboard for tests and demos.</summary>
public sealed class ScriptedKeyboard
{
    private readonly Queue<KeyboardSnapshot> _frames = new();
    public ScriptedKeyboard Press(GameKey key, params GameKey[] held)
    {
        var s = new KeyboardSnapshot();
        s.Pressed.Add(key);
        foreach (GameKey h in held) s.Held.Add(h);
        _frames.Enqueue(s);
        return this;
    }
    public KeyboardSnapshot Next() => _frames.Count > 0 ? _frames.Dequeue() : new KeyboardSnapshot();
}

/// <summary>
/// Mode-scoped key routing over snapshots. THE ORDER IS THE WHOLE POINT:
/// the mode and modifier tests run before the key is looked at. The old
/// engine's key query was consuming — reading a key cleared it — so a
/// handler that read first and declined on a modifier destroyed the press
/// for the modified handler checked later (that is what once left
/// shift+M and shift+C permanently dead). A snapshot cannot be destroyed
/// by reading it, and this router only reports a press it will act on.
/// </summary>
public sealed class ModeKeyRouter
{
    private readonly InputModeStack _modes;
    private readonly Action? _onActed;

    /// <param name="onActed">Called when a press is acted on — the client
    /// passes speech interruption, because a key press always interrupts.</param>
    public ModeKeyRouter(InputModeStack modes, Action? onActed = null)
    { _modes = modes; _onActed = onActed; }

    public bool Pressed(KeyboardSnapshot keys, InputMode mode, GameKey key, bool allowModifiers = false)
    {
        if (!_modes.Owns(mode)) return false;
        if (!allowModifiers && keys.AnyModifier) return false; // decline before touching the key
        if (!keys.Pressed.Contains(key)) return false;
        _onActed?.Invoke();
        return true;
    }

    public bool Held(KeyboardSnapshot keys, InputMode mode, GameKey key) =>
        _modes.Owns(mode) && keys.Held.Contains(key);
}
