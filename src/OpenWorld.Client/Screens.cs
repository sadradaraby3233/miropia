using System.Runtime.InteropServices;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;
using OpenWorld.Shared;
using OpenWorld.Engine.World;
using OpenWorld.Server;

namespace OpenWorld.Client;

public static class ConsoleKeys
{
    public static Action? ToggleKeyboardSounds { get; set; }
    /// <summary>Console key to engine key. Character echo and form
    /// typing ride on KeyChar; navigation rides on the mapped key.</summary>
    public static (GameKey Key, char Typed, bool Shift, bool Alt, bool Control) Map(ConsoleKeyInfo k)
    {
        bool shift = (k.Modifiers & ConsoleModifiers.Shift) != 0;
        bool alt = (k.Modifiers & ConsoleModifiers.Alt) != 0;
        bool control = (k.Modifiers & ConsoleModifiers.Control) != 0;
        // A Unix PTY sends Ctrl-Space (also commonly Ctrl-2) as NUL. .NET reports Ctrl-D2.
        if (!OperatingSystem.IsWindows() && control && !alt && k.Key == ConsoleKey.D2 && k.KeyChar == '\0')
            return (GameKey.Space, ' ', shift, alt, true);
        GameKey key = k.Key switch
        {
            ConsoleKey.Tab => GameKey.Tab,
            ConsoleKey.Escape => GameKey.Escape,
            ConsoleKey.Enter => GameKey.Enter,
            ConsoleKey.Backspace => GameKey.Backspace,
            ConsoleKey.Delete => GameKey.Delete,
            ConsoleKey.LeftArrow => GameKey.Left,
            ConsoleKey.RightArrow => GameKey.Right,
            ConsoleKey.UpArrow => GameKey.Up,
            ConsoleKey.DownArrow => GameKey.Down,
            ConsoleKey.Home => GameKey.Home,
            ConsoleKey.End => GameKey.End,
            ConsoleKey.PageUp => GameKey.PageUp,
            ConsoleKey.PageDown => GameKey.PageDown,
            ConsoleKey.Spacebar => GameKey.Space,
            ConsoleKey.F1 => GameKey.F1,
            ConsoleKey.F2 => GameKey.F2,
            ConsoleKey.F3 => GameKey.F3,
            ConsoleKey.F4 => GameKey.F4,
            ConsoleKey.F5 => GameKey.F5,
            ConsoleKey.F6 => GameKey.F6,
            ConsoleKey.F7 => GameKey.F7,
            ConsoleKey.F8 => GameKey.F8,
            ConsoleKey.F9 => GameKey.F9,
            ConsoleKey.F10 => GameKey.F10,
            ConsoleKey.F11 => GameKey.F11,
            ConsoleKey.F12 => GameKey.F12,
            _ => MapChar(k.KeyChar)
        };
        return (key, k.KeyChar, shift, alt, control);
    }

    private static GameKey MapChar(char c)
    {
        char up = char.ToUpperInvariant(c);
        if (up is >= 'A' and <= 'Z') return Enum.Parse<GameKey>(up.ToString());
        if (up is >= '0' and <= '9') return Enum.Parse<GameKey>("D" + up);
        return GameKey.None;
    }

    public static bool Available
    {
        get { try { return Console.KeyAvailable; } catch (Exception) { return false; } }
    }

    public static bool TryRead(out ConsoleKeyInfo key)
    {
        key = default;
        while (Available)
        {
            key = Console.ReadKey(intercept: true);
            if (key.Key != ConsoleKey.F3 || key.Modifiers != 0 || ToggleKeyboardSounds is null) return true;
            ToggleKeyboardSounds();
        }
        return false;
    }
}

/// <summary>Host input shared by the title menu and the in-session screens.</summary>
public interface IDesktopInput
{
    bool TryRead(out DesktopKeyEvent input);
}

// Key is the existing screen mapping. ShortcutKey also preserves a logical
// letter when a modifier or host swallows the printable character.
public readonly record struct DesktopKeyEvent(GameKey Key, GameKey ShortcutKey, char Typed,
    bool Shift, bool Alt, bool Control);

public sealed class ConsoleDesktopInput : IDesktopInput
{
    public bool TryRead(out DesktopKeyEvent input)
    {
        input = default;
        if (!ConsoleKeys.TryRead(out var raw)) return false;
        input = Map(raw);
        return true;
    }

    public static DesktopKeyEvent Map(ConsoleKeyInfo raw)
    {
        var (key, typed, shift, alt, control) = ConsoleKeys.Map(raw);
        var shortcut = key == GameKey.None && raw.Key is >= ConsoleKey.A and <= ConsoleKey.Z
            ? (GameKey)((int)GameKey.A + ((int)raw.Key - (int)ConsoleKey.A)) : key;
        return new(key, shortcut, typed, shift, alt, control);
    }
}

/// <summary>
/// The client's screens. Flat menus by default; speech-only forms —
/// speaking exactly like a screen reader ("Account name, edit, blank")
/// — only where several fields are filled in together, which is the
/// account screens' whole shape. Every screen pumps the world while it
/// is open: a form must never starve the connection.
/// </summary>
public sealed class Screens : IClientPresentation
{
    private readonly SpeechOutput _speech;
    private readonly IDesktopInput _input;
    public bool EchoCharacters { get; set; } = true;
    public ClientTypingFeedback? TypingFeedback { get; set; }

    private int _pumping;
    public bool PumpingScreen => _pumping > 0;
    public bool UsesWindowsWorldControls => OperatingSystem.IsWindows();

    private void PumpScreen(Action pump)
    {
        _pumping++;
        try { pump(); }
        finally { _pumping--; }
    }

    public Screens(SpeechOutput speech, IDesktopInput? input = null)
    {
        _speech = speech;
        _input = input ?? new ConsoleDesktopInput();
    }

    private readonly WindowsDuckChord _duck = new();
    private const int VirtualControl = 0x11, VirtualDown = 0x28;

    [DllImport("user32.dll", ExactSpelling = true)] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetForegroundWindow();

    private static bool DuckChordHeld() => GetAsyncKeyState(VirtualControl) < 0 && GetAsyncKeyState(VirtualDown) < 0;

    public bool ReleaseInterruptedDuck() => OperatingSystem.IsWindows() && _duck.IsHeld &&
        _duck.ReleaseIfNeeded(DuckChordHeld(), GetForegroundWindow());

    public bool TryRead(out ClientInput input)
    {
        input = default;
        bool windows = OperatingSystem.IsWindows();
        // Console.ReadKey provides focused key presses, not key-up. Only poll
        // Ctrl/Down release after the world console receives that key chord.
        if (ReleaseInterruptedDuck())
        {
            input = new(GameKey.None, WorldControl: WorldControl.DuckEnd);
            return true;
        }
        if (!_input.TryRead(out var raw)) return false;
        var (key, shortcut, typed, shift, alt, control) = raw;
        if (windows && key == GameKey.Down && control && !shift && !alt)
        {
            if (!_duck.Begin(DuckChordHeld(), GetForegroundWindow())) return false;
            input = new(GameKey.None, WorldControl: WorldControl.DuckStart);
            return true;
        }
        input = new(shortcut, typed, shift, alt, control);
        return true;
    }


    /// <summary>Drive a form from the caller's loop until a button is
    /// pressed or it is cancelled. pump advances the world/network.</summary>
    public void RunForm(AudioForm form, Action pump)
    {
        form.AnnounceFocused();
        FormControl? autoShown = null;
        while (!form.Done)
        {
            PumpScreen(pump);
            if (form.Focused != autoShown)
            {
                autoShown = form.Focused;
                if (autoShown is EditControl { ReadOnly: false } automatic)
                {
                    if (_input is SdlDesktopInput { HasTouch: true }) OpenSdlEditor(automatic, pump);
                    else if (_input is ConsoleDesktopInput && OperatingSystem.IsWindows() && WindowsTouchEditor.HasTouch)
                        OpenTouchEditor(automatic, pump);
                }
            }
            if (_input.TryRead(out var raw))
            {
                _speech.InterruptForInput();
                var (key, _, typed, shift, alt, control) = raw;
                if (key == GameKey.F2 && !shift && !alt && !control && form.Focused is EditControl { ReadOnly: false } touchField)
                {
                    if (_input is SdlDesktopInput) { OpenSdlEditor(touchField, pump); continue; }
                    if (OperatingSystem.IsWindows()) { OpenTouchEditor(touchField, pump); continue; }
                }
                bool wasEditing = form.Focused is EditControl { ReadOnly: false } or ComboControl;
                if (form.Handle(key, typed, shift, alt, control) && wasEditing)
                    TypingFeedback?.Physical(key, typed, alt, control);
            }
            else Thread.Sleep(5);
        }
    }

    private void OpenSdlEditor(EditControl edit, Action pump)
    {
        if (_input is SdlDesktopInput sdl && sdl.Edit(edit, _speech, TypingFeedback, () => PumpScreen(pump)) is { } input)
        { edit.Text = input.Text; edit.Cursor = input.Cursor; }
        if (edit.Masked) _speech.Say(edit.Label + ", protected.");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void OpenTouchEditor(EditControl edit, Action pump)
    {
        if (WindowsTouchEditor.Edit(edit, _speech, TypingFeedback, () => PumpScreen(pump)) is { } input)
        { edit.Text = input.Text; edit.Cursor = input.Cursor; }
        if (edit.Masked) _speech.Say(edit.Label + ", protected.");
    }

    /// <summary>A message the player reads at their own pace: any arrow
    /// repeats it, Enter or Escape dismisses. Never returns early, so
    /// nothing important scrolls past unheard.</summary>
    public void Dlg(string message, Action pump, string sound = "")
    {
        _speech.Say(message, SpeechPriority.Response);
        while (true)
        {
            PumpScreen(pump);
            if (_input.TryRead(out var raw))
            {
                _speech.InterruptForInput();
                var key = raw.Key;
                if (key is GameKey.Enter or GameKey.Escape) return;
                if (key is GameKey.Left or GameKey.Right or GameKey.Up or GameKey.Down)
                    _speech.Say(message, SpeechPriority.Response);
            }
            else Thread.Sleep(5);
        }
    }

    public Credentials? SignInForm(Action pump, string presetName = "") =>
        ClientAccountForms.SignIn(this, _speech, pump, presetName, EchoCharacters);

    public Credentials? CreateAccountForm(Action pump) =>
        ClientAccountForms.Create(this, _speech, pump, EchoCharacters);

    /// <summary>Options as one form — the place sliders, a radio group
    /// and a combo box earn their keep. Returns true if saved.</summary>
    public bool OptionsForm(SettingsStore settings, Action pump)
    {
        var form = new AudioForm(_speech) { EchoCharacters = EchoCharacters };
        SliderControl music = form.AddSlider("Music volume", -40, 0, settings.VolumeMusic, 1);
        music.HelpText = "How loud music is, in decibels. Zero is loudest.";
        SliderControl sfx = form.AddSlider("Effects volume", -40, 0, settings.VolumeSfx, 1);
        CheckBoxControl hrtf = form.AddCheckBox("Binaural sound (HRTF)", settings.Hrtf);
        CheckBoxControl echo = form.AddCheckBox("Echo characters while typing", settings.EchoCharacters);
        CheckBoxControl wrap = form.AddCheckBox("Menus wrap around", settings.MenuWrap);
        var verbosity = form.AddRadioGroup("verbosity",
            new[] { "Terse speech", "Normal speech", "Verbose speech" }, (int)settings.Verbosity);
        ComboControl channel = form.AddCombo("Chat channel", ChatRules.ChannelNames,
            ChatRules.ChannelDisplayName(settings.ChatChannel));
        var turn = form.AddRadioGroup("turning", new[] { "Turn 15 degrees", "Turn 45 degrees", "Turn 90 degrees" },
            settings.TurnDegrees switch { 15 => 0, 90 => 2, _ => 1 });
        var sizing = form.AddRadioGroup("measurements", Measure.SizingNames, (int)settings.Sizing);
        sizing[0].HelpText = "How distances and sizes are spoken. The world itself never changes.";
        var weight = form.AddRadioGroup("weights", Measure.WeightNames, (int)settings.Weight);
        ButtonControl save = form.AddButton("Save options", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        RunForm(form, pump);
        if (form.Cancelled || form.Pressed != save) return false;
        settings.VolumeMusic = music.Value; settings.VolumeSfx = sfx.Value;
        settings.Hrtf = hrtf.Checked; settings.EchoCharacters = echo.Checked; EchoCharacters = echo.Checked;
        settings.MenuWrap = wrap.Checked;
        settings.Verbosity = (OpenWorld.Engine.Audio.Verbosity)verbosity.FindIndex(r => r.Selected);
        int ci = Array.IndexOf(ChatRules.ChannelNames, channel.Text);
        if (ci >= 0) settings.ChatChannel = ChatRules.ChannelIds[ci];
        settings.TurnDegrees = turn.FindIndex(r => r.Selected) switch { 0 => 15, 2 => 90, _ => 45 };
        settings.Sizing = (SizingMetric)sizing.FindIndex(r => r.Selected);
        settings.Weight = (WeightMetric)weight.FindIndex(r => r.Selected);
        bool saved = settings.Save();
        _speech.Say(OptionsSavedMessage(saved), SpeechPriority.Response);
        return true;
    }

    /// <summary>What the Options screen says after trying to save. A save that
    /// failed must not be reported as a success: a player who cannot see the
    /// screen has no other way to find out. The update and typing-sound toggles
    /// already report a failed save this way. The failure sentence says only
    /// that the save failed, because what still applies afterwards depends on
    /// why it failed.</summary>
    public static string OptionsSavedMessage(bool saved) =>
        saved ? "Options saved." : "The options could not be saved.";

    /// <summary>One line of text (chat, names, quantities): an edit and
    /// two buttons, the smallest form there is. "" if backed out.</summary>
    public string AskText(string title, string prompt, Action pump, string preset = "")
    {
        var form = new AudioForm(_speech) { EchoCharacters = EchoCharacters };
        EditControl box = form.AddEdit(prompt, preset);
        ButtonControl ok = form.AddButton("OK", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        RunForm(form, pump);
        return form.Pressed == ok ? box.Text : "";
    }

    /// <summary>Speak a list of choices; Up/Down move, Enter picks,
    /// Escape cancels (returns -1). The world keeps pumping via pump.</summary>
    public int Choose(string title, List<string> labels, Action pump, int initialIndex = 0, Func<bool>? keepOpen = null)
        => Browse(title, labels, pump, initialIndex, keepOpen, null, null);

    public void PreviewChoices(string title, List<string> labels, Action pump,
                               Func<int, bool> preview, Action stop, Func<bool>? keepOpen)
        => Browse(title, labels, pump, 0, keepOpen, preview, stop);

    private int Browse(string title, List<string> labels, Action pump, int initialIndex, Func<bool>? keepOpen,
                       Func<int, bool>? preview, Action? stop)
    {
        if (labels.Count == 0) return -1;
        int index = Math.Clamp(initialIndex, 0, labels.Count - 1);
        _speech.SayMenuOpening(title, labels[index]);
        try
        {
            while (true)
            {
                PumpScreen(pump);
                if (keepOpen is not null && !keepOpen()) return -1;
                if (!_input.TryRead(out var raw)) { Thread.Sleep(5); continue; }
                _speech.InterruptForInput();
                var key = raw.Key;
                if (key == GameKey.Escape) return -1;
                if (key == GameKey.Enter)
                {
                    if (preview is null) return index;
                    if (!preview(index)) _speech.Say("This sound cannot be played with the current audio setup.", SpeechPriority.Response);
                    continue;
                }
                if (key is GameKey.Down or GameKey.Up or GameKey.Home or GameKey.End)
                {
                    stop?.Invoke();
                    index = key switch
                    {
                        GameKey.Home => 0,
                        GameKey.End => labels.Count - 1,
                        GameKey.Down => (index + 1) % labels.Count,
                        _ => (index - 1 + labels.Count) % labels.Count
                    };
                    _speech.Say(labels[index], SpeechPriority.Response);
                }
                if (key == GameKey.Space)
                {
                    stop?.Invoke();
                    _speech.Say(labels[index], SpeechPriority.Response);
                }
            }
        }
        finally { stop?.Invoke(); }
    }
}
