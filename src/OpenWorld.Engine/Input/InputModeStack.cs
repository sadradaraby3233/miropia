namespace OpenWorld.Engine.Input;

/// <summary>Exactly one thing owns the keyboard at a time (aidocks/02 §1).
/// Behaviour preserved from the previous engine (see MIGRATION.md)
/// menu opened from a dialog returns to the dialog, not to the world.</summary>
public enum InputMode { World, Menu, Dialog, TextEntry, Form }

public sealed class InputModeStack
{
    private readonly Stack<InputMode> _stack = new();
    public InputMode Current => _stack.Count > 0 ? _stack.Peek() : InputMode.World;
    public int Depth => _stack.Count;
    public bool Owns(InputMode mode) => Current == mode;

    public void Push(InputMode mode) => _stack.Push(mode);

    public InputMode Pop()
    {
        if (_stack.Count == 0) throw new InvalidOperationException("Input mode stack underflow: Pop() with nothing pushed.");
        return _stack.Pop();
    }

    /// <summary>Back to the world unconditionally. Used by the crash handler:
    /// whatever was open is abandoned, so the main menu owns the keyboard again.</summary>
    public void Reset() => _stack.Clear();
}
