using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Input;

namespace OpenWorld.Engine.Forms;

/// <summary>
/// The words a form uses for control roles. In a screen reader these
/// come from the reader and the user's language; a speech-only form
/// knows neither, so they live in this table — localisable, never
/// hardcoded at a call site, and defaulting to the NVDA-style English
/// the previous engine's forms spoke ("edit, blank", "check box,
/// checked", "list, 3 of 7, selected"). Change the table and the whole
/// game's forms change accent; nothing else needs to know.
/// </summary>
public sealed class FormSpeechTable
{
    public string Edit = "edit";
    public string Button = "button";
    public string CheckBox = "check box";
    public string List = "list";
    public string Blank = "blank";
    public string Checked = "checked";
    public string NotChecked = "not checked";
    public string Protected = "protected";
    public string Selected = "selected";
    public string Star = "star";          // echoed for a masked character
    public string Deleted = "deleted";
    public string Default = "default";
    public string Slider = "slider";
    public string RadioButton = "radio button";
    public string ComboBox = "combo box";
    public string ReadOnly = "read only";
    public string NewLine = "new line";
    public Func<int, int, string> Position = (i, n) => $"{i} of {n}";
    public Func<double, string> Percent = v => $"{Math.Round(v, MidpointRounding.AwayFromZero)} percent";
}

/// <summary>One keyboard shortcut: a key plus the modifiers that must
/// be held with it. Used for form button bindings.</summary>
public readonly record struct KeyBinding(GameKey Key, bool Alt = false, bool Control = false, bool Shift = false)
{
    public bool Matches(GameKey key, bool alt, bool control, bool shift) =>
        Key == key && Alt == alt && Control == control && Shift == shift;
    public override string ToString() =>
        (Alt ? "Alt+" : "") + (Control ? "Control+" : "") + (Shift ? "Shift+" : "") + Key;
}

/// <summary>
/// The form button shortcuts, global to the whole engine: every form
/// in the game answers to these unless it overrides them, so a player
/// learns one pair of keys and they work everywhere. Defaults follow
/// the classic dialogue convention — Alt+O for OK, Alt+C for Cancel.
/// Change them here (or per form) and every screen follows.
/// </summary>
public static class FormShortcuts
{
    public static KeyBinding Ok = new(GameKey.O, Alt: true);
    public static KeyBinding Cancel = new(GameKey.C, Alt: true);
}

public abstract class FormControl
{
    public required string Label { get; init; }
    /// <summary>Spoken when the player asks for help on this control
    /// (F1) — the spoken equivalent of a tooltip.</summary>
    public string HelpText = "";
    public abstract string Announce(FormSpeechTable speech);
}

/// <summary>A slider: arrows step, PageUp/PageDown stride, Home/End the
/// ends. Announces as a percentage unless the table says otherwise —
/// volume and sensitivity are the game's sliders.</summary>
public sealed class SliderControl : FormControl
{
    public double Min, Max = 100, Value, Step = 1, LargeStep = 10;
    public double Fraction => Max <= Min ? 0 : (Value - Min) / (Max - Min);
    public override string Announce(FormSpeechTable s) =>
        $"{Label}, {s.Slider}, {s.Percent(Fraction * 100)}";
}

/// <summary>One of a set, chosen with arrows like a real radio group:
/// moving selects, it does not just focus.</summary>
public sealed class RadioControl : FormControl
{
    public string Group = "";
    public bool Selected;
    public int GroupIndex, GroupCount;
    public override string Announce(FormSpeechTable s) =>
        $"{Label}, {s.RadioButton}, {(Selected ? s.Selected : s.NotChecked)}, {s.Position(GroupIndex + 1, GroupCount)}";
}

/// <summary>An edit with suggestions: type freely, or arrow through the
/// list to fill the box. "Combo box" is what a screen reader calls it,
/// so that is what it is called here.</summary>
public sealed class ComboControl : FormControl
{
    public string Text = "";
    public List<string> Items { get; } = new();
    public int ItemIndex = -1;
    public override string Announce(FormSpeechTable s) =>
        Text.Length == 0 ? $"{Label}, {s.ComboBox}, {s.Blank}" : $"{Label}, {s.ComboBox}, {Text}";
}

public sealed class EditControl : FormControl
{
    public string Text = "";
    public bool Masked;
    public bool ReadOnly;
    public bool MultiLine;
    public int MaxLength;                 // 0 = unlimited
    public int Cursor;                    // insertion point within Text
    public override string Announce(FormSpeechTable s)
    {
        string ro = ReadOnly ? $", {s.ReadOnly}" : "";
        if (Masked) return Text.Length == 0 ? $"{Label}, {s.Edit}, {s.Protected}, {s.Blank}{ro}"
                                            : $"{Label}, {s.Edit}, {s.Protected}{ro}";
        return Text.Length == 0 ? $"{Label}, {s.Edit}, {s.Blank}{ro}" : $"{Label}, {s.Edit}, {Text}{ro}";
    }
}

public sealed class ButtonControl : FormControl
{
    public bool IsDefault, IsCancel;
    public override string Announce(FormSpeechTable s) =>
        IsDefault ? $"{Label}, {s.Button}, {s.Default}" : $"{Label}, {s.Button}";
}

public sealed class CheckBoxControl : FormControl
{
    public bool Checked;
    public override string Announce(FormSpeechTable s) =>
        $"{Label}, {s.CheckBox}, {(Checked ? s.Checked : s.NotChecked)}";
}

public sealed class ListControl : FormControl
{
    public Action<int>? ActivateSelection { get; set; }
    public List<string> Items { get; } = new();
    public int SelectedIndex = -1;
    public string SelectedItem => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : "";
    public override string Announce(FormSpeechTable s)
    {
        if (Items.Count == 0 || SelectedIndex < 0) return $"{Label}, {s.List}, {s.Blank}";
        return $"{Label}, {s.List}, {SelectedItem}, {s.Position(SelectedIndex + 1, Items.Count)}, {s.Selected}";
    }
    /// <summary>What moving inside the list says: the item and its
    /// position, not the label again — a screen reader doesn't repeat
    /// the frame on every arrow.</summary>
    public string AnnounceItem(FormSpeechTable s) =>
        Items.Count == 0 || SelectedIndex < 0 ? s.Blank
            : $"{SelectedItem}, {s.Position(SelectedIndex + 1, Items.Count)}, {s.Selected}";
}

/// <summary>
/// A speech-only form: the control model the previous engine's audio form provided,
/// kept because its presentation is what players know — focus a field
/// and you hear its label, its role, and its state, exactly as NVDA
/// would read a real dialogue ("Account name, edit, blank").
///
/// What it deliberately does better than the original:
///  - role words come from a FormSpeechTable (localisation), not
///    hardcoded English;
///  - character echo and deletion echo while typing (masked fields
///    echo "star", never the character);
///  - a validation failure moves focus to the offending control and
///    says what to do — Complain() — instead of announcing "invalid"
///    from nowhere;
///  - dependent lists (the birthday day-list) rebuild through the
///    SelectionChanged event without losing focus;
///  - the form is a model driven by key snapshots from the caller's
///    loop, so the world keeps ticking while it is open. There is no
///    blocking monitor() that can starve a network peer.
/// </summary>
public sealed class AudioForm
{
    private readonly SpeechOutput _speech;
    private readonly List<FormControl> _controls = new();

    public AudioForm(SpeechOutput speech) => _speech = speech;
    public string Title { get; set; } = "";
    public string ValidationMessage { get; private set; } = "";
    public string TakeValidationMessage()
    {
        string value = ValidationMessage;
        ValidationMessage = "";
        return value;
    }
    public FormSpeechTable SpeechTable { get; set; } = new();
    public IReadOnlyList<FormControl> Controls => _controls;
    public int FocusIndex { get; private set; } = -1;
    public FormControl? Focused => FocusIndex >= 0 && FocusIndex < _controls.Count ? _controls[FocusIndex] : null;

    /// <summary>Echo typed characters (screen readers do; a form that
    /// types silently is a form you cannot proofread).</summary>
    public bool EchoCharacters { get; set; } = true;

    /// <summary>A button was activated (by Space/Enter on it, or Enter
    /// anywhere for the default button).</summary>
    public ButtonControl? Pressed { get; private set; }
    /// <summary>Escape, or the cancel button. The form is done either way.</summary>
    public bool Cancelled { get; private set; }
    public bool Done => Pressed is not null || Cancelled;

    /// <summary>Clear the outcome so the same form can be driven again
    /// after a validation complaint (focus stays where Complain put it).</summary>
    public void ResetOutcome() { Pressed = null; Cancelled = false; }

    public event Action<ListControl>? SelectionChanged;

    /// <summary>Per-form overrides of the global FormShortcuts; null
    /// means "use the engine-wide binding".</summary>
    public KeyBinding? OkShortcut, CancelShortcut;

    public EditControl AddEdit(string label, string preset = "", bool masked = false, int maxLength = 0)
    {
        var c = new EditControl { Label = label, Masked = masked, MaxLength = maxLength, Text = preset, Cursor = preset.Length };
        _controls.Add(c); FocusFirst();
        return c;
    }

    public ButtonControl AddButton(string label, bool isDefault = false, bool isCancel = false)
    {
        var c = new ButtonControl { Label = label, IsDefault = isDefault, IsCancel = isCancel };
        _controls.Add(c); FocusFirst();
        return c;
    }

    public CheckBoxControl AddCheckBox(string label, bool isChecked = false)
    {
        var c = new CheckBoxControl { Label = label, Checked = isChecked };
        _controls.Add(c); FocusFirst();
        return c;
    }

    public ListControl AddList(string label, IEnumerable<string>? items = null)
    {
        var c = new ListControl { Label = label };
        if (items is not null) c.Items.AddRange(items);
        if (c.Items.Count > 0) c.SelectedIndex = 0;
        _controls.Add(c); FocusFirst();
        return c;
    }

    public SliderControl AddSlider(string label, double min, double max, double value, double step = 1)
    {
        var c = new SliderControl { Label = label, Min = min, Max = max, Value = Math.Clamp(value, min, max), Step = step };
        _controls.Add(c); FocusFirst();
        return c;
    }

    /// <summary>Add a whole radio group; the first item starts selected
    /// unless selectedIndex says otherwise.</summary>
    public List<RadioControl> AddRadioGroup(string group, IEnumerable<string> labels, int selectedIndex = 0)
    {
        var list = labels.Select(l => new RadioControl { Label = l, Group = group }).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            list[i].GroupIndex = i; list[i].GroupCount = list.Count;
            list[i].Selected = i == selectedIndex;
            _controls.Add(list[i]);
        }
        FocusFirst();
        return list;
    }

    public ComboControl AddCombo(string label, IEnumerable<string>? items = null, string preset = "")
    {
        var c = new ComboControl { Label = label, Text = preset };
        if (items is not null) c.Items.AddRange(items);
        _controls.Add(c); FocusFirst();
        return c;
    }

    // Native presenters make the same state transitions on the owning game
    // thread, without pretending the user pressed a desktop key sequence.
    public void Select(ListControl list, int index)
    {
        if (!_controls.Contains(list) || index < 0 || index >= list.Items.Count || list.SelectedIndex == index) return;
        list.SelectedIndex = index;
        SelectionChanged?.Invoke(list);
    }

    public void SetSlider(SliderControl slider, double value)
    {
        if (!_controls.Contains(slider)) return;
        double next = Math.Clamp(value, slider.Min, slider.Max);
        if (slider.Value == next) return;
        slider.Value = next;
        ValueChanged?.Invoke(slider);
    }

    public void Select(RadioControl radio)
    {
        if (!_controls.Contains(radio) || radio.Selected) return;
        foreach (var sibling in _controls.OfType<RadioControl>().Where(x => x.Group == radio.Group))
            sibling.Selected = sibling == radio;
        RadioChanged?.Invoke(radio);
    }

    public event Action<SliderControl>? ValueChanged;
    public event Action<RadioControl>? RadioChanged;

    private void FocusFirst() { if (FocusIndex < 0 && _controls.Count > 0) FocusIndex = 0; }

    public void Focus(FormControl control, bool announce = true)
    {
        int i = _controls.IndexOf(control);
        if (i < 0) return;
        FocusIndex = i;
        if (announce) AnnounceFocused();
    }

    public void AnnounceFocused()
    {
        if (Focused is not null) _speech.Say(Focused.Announce(SpeechTable), SpeechPriority.Response);
    }

    /// <summary>Validation failed on this control: put the player on it
    /// and say what to do. Being told "invalid input" while focus stays
    /// on the submit button is useless when you cannot see which field
    /// is red — this is the rule the account screens were built on.</summary>
    public void Complain(FormControl control, string problem)
    {
        Focus(control, announce: false);
        ValidationMessage = problem;
        _speech.Say(problem, SpeechPriority.Critical);
        AnnounceFocused();
    }

    /// <summary>Feed one key. typed is the character for printable keys
    /// ('\0' for none). Returns true if the key belonged to the form.</summary>
    public bool Handle(GameKey key, char typed = '\0', bool shift = false, bool alt = false, bool control = false)
    {
        if (Done) return false;
        // Global button shortcuts first: they belong to the form, not
        // to whichever control happens to hold focus.
        if ((OkShortcut ?? FormShortcuts.Ok).Matches(key, alt, control, shift))
        {
            if (_controls.OfType<ButtonControl>().FirstOrDefault(x => x.IsDefault) is { } ok) { Pressed = ok; return true; }
        }
        if ((CancelShortcut ?? FormShortcuts.Cancel).Matches(key, alt, control, shift))
        {
            Cancelled = true;
            return true;
        }
        switch (key)
        {
            case GameKey.Tab: MoveFocus(shift ? -1 : 1); return true;
            case GameKey.Escape:
                Cancelled = true;
                return true;
            case GameKey.Enter:
                if (Focused is EditControl { MultiLine: true } or RadioControl) break; // handled below, not a submit
                if (Focused is ButtonControl b) { Pressed = b; return true; }
                if (Focused is ListControl { ActivateSelection: { } activate, SelectedIndex: >= 0 } list)
                { activate(list.SelectedIndex); return true; }
                if (_controls.OfType<ButtonControl>().FirstOrDefault(x => x.IsDefault) is { } d) { Pressed = d; return true; }
                return true;
        }
        if (key == GameKey.F1)
        {
            if (Focused is not null)
                _speech.Say(Focused.HelpText.Length > 0 ? Focused.HelpText : Focused.Announce(SpeechTable), SpeechPriority.Response);
            return true;
        }
        switch (Focused)
        {
            case SliderControl slider: return HandleSlider(slider, key);
            case RadioControl radio: return HandleRadio(radio, key);
            case ComboControl combo: return HandleCombo(combo, key, typed);
            case ListControl list: return HandleList(list, key);
            case EditControl edit: return HandleEdit(edit, key, typed);
            case CheckBoxControl box:
                if (key == GameKey.Space) { box.Checked = !box.Checked; AnnounceFocused(); return true; }
                if (key is GameKey.Down or GameKey.Up) { MoveFocus(key == GameKey.Down ? 1 : -1); return true; }
                return false;
            case ButtonControl button:
                if (key == GameKey.Space) { Pressed = button; return true; }
                if (key is GameKey.Down or GameKey.Up) { MoveFocus(key == GameKey.Down ? 1 : -1); return true; }
                return false;
            default: return false;
        }
    }

    private void MoveFocus(int delta)
    {
        if (_controls.Count == 0) return;
        FocusIndex = (FocusIndex + delta + _controls.Count) % _controls.Count;
        AnnounceFocused();
    }

    private bool HandleSlider(SliderControl slider, GameKey key)
    {
        double next = key switch
        {
            GameKey.Right or GameKey.Up => slider.Value + slider.Step,
            GameKey.Left or GameKey.Down => slider.Value - slider.Step,
            GameKey.PageUp => slider.Value + slider.LargeStep,
            GameKey.PageDown => slider.Value - slider.LargeStep,
            GameKey.Home => slider.Min,
            GameKey.End => slider.Max,
            _ => slider.Value
        };
        if (key is GameKey.Tab) return false;
        if (next == slider.Value && key is not (GameKey.Home or GameKey.End)) return true;
        slider.Value = Math.Clamp(next, slider.Min, slider.Max);
        _speech.Say(SpeechTable.Percent(slider.Fraction * 100), SpeechPriority.Response);
        ValueChanged?.Invoke(slider);
        return true;
    }

    private bool HandleRadio(RadioControl radio, GameKey key)
    {
        var group = _controls.OfType<RadioControl>().Where(r => r.Group == radio.Group).ToList();
        switch (key)
        {
            case GameKey.Space: case GameKey.Enter:
                SelectRadio(group, radio);
                return true;
            case GameKey.Down: case GameKey.Right: case GameKey.Up: case GameKey.Left:
            {
                int i = group.IndexOf(radio);
                int next = (i + (key is GameKey.Down or GameKey.Right ? 1 : -1) + group.Count) % group.Count;
                SelectRadio(group, group[next]);
                Focus(group[next], announce: false);
                _speech.Say(group[next].Announce(SpeechTable), SpeechPriority.Response);
                return true;
            }
            default: return false;
        }
    }

    private void SelectRadio(List<RadioControl> group, RadioControl chosen)
    {
        foreach (RadioControl r in group) r.Selected = r == chosen;
        RadioChanged?.Invoke(chosen);
    }

    private bool HandleCombo(ComboControl combo, GameKey key, char typed)
    {
        switch (key)
        {
            case GameKey.Down: case GameKey.Up:
                if (combo.Items.Count == 0) return true;
                combo.ItemIndex = Math.Clamp(combo.ItemIndex + (key == GameKey.Down ? 1 : -1), 0, combo.Items.Count - 1);
                combo.Text = combo.Items[combo.ItemIndex];
                _speech.Say(combo.Text, SpeechPriority.Response);
                return true;
            case GameKey.Backspace:
                if (combo.Text.Length > 0) combo.Text = combo.Text[..^1];
                return true;
            default:
                if (typed >= ' ' && typed != (char)127)
                {
                    combo.Text += typed;
                    if (EchoCharacters) _speech.Say(typed.ToString(), SpeechPriority.Response);
                    return true;
                }
                return false;
        }
    }

    private bool HandleList(ListControl list, GameKey key)
    {
        switch (key)
        {
            case GameKey.Down: case GameKey.Up:
            {
                if (list.Items.Count == 0) return true;
                int next = Math.Clamp(list.SelectedIndex + (key == GameKey.Down ? 1 : -1), 0, list.Items.Count - 1);
                if (next != list.SelectedIndex)
                {
                    list.SelectedIndex = next;
                    _speech.Say(list.AnnounceItem(SpeechTable), SpeechPriority.Response);
                    SelectionChanged?.Invoke(list);
                }
                return true;
            }
            case GameKey.Home: case GameKey.End:
                if (list.Items.Count == 0) return true;
                list.SelectedIndex = key == GameKey.Home ? 0 : list.Items.Count - 1;
                _speech.Say(list.AnnounceItem(SpeechTable), SpeechPriority.Response);
                SelectionChanged?.Invoke(list);
                return true;
            default:
                return false;
        }
    }

    private bool HandleEdit(EditControl edit, GameKey key, char typed)
    {
        switch (key)
        {
            case GameKey.Backspace:
                if (edit.ReadOnly) return true;
                if (edit.Cursor > 0)
                {
                    char gone = edit.Text[edit.Cursor - 1];
                    edit.Text = edit.Text.Remove(edit.Cursor - 1, 1);
                    edit.Cursor--;
                    if (EchoCharacters) _speech.Say(edit.Masked ? SpeechTable.Star + " " + SpeechTable.Deleted : gone + " " + SpeechTable.Deleted, SpeechPriority.Response);
                }
                return true;
            case GameKey.Delete:
                if (!edit.ReadOnly && edit.Cursor < edit.Text.Length) edit.Text = edit.Text.Remove(edit.Cursor, 1);
                return true;
            case GameKey.Enter when edit.MultiLine:
                if (edit.ReadOnly) return true;
                edit.Text = edit.Text.Insert(edit.Cursor, "\n");
                edit.Cursor++;
                if (EchoCharacters) _speech.Say(SpeechTable.NewLine, SpeechPriority.Response);
                return true;
            case GameKey.Left:
                if (edit.Cursor > 0) { edit.Cursor--; EchoCursorChar(edit); }
                return true;
            case GameKey.Right:
                if (edit.Cursor < edit.Text.Length) { EchoCursorChar(edit, atCursor: true); edit.Cursor++; }
                return true;
            case GameKey.Home: edit.Cursor = 0; return true;
            case GameKey.End: edit.Cursor = edit.Text.Length; return true;
            case GameKey.Down: case GameKey.Up:
                MoveFocus(key == GameKey.Down ? 1 : -1); return true;
            default:
                if (typed >= ' ' && typed != (char)127)
                {
                    if (edit.ReadOnly) return true;
                    if (edit.MaxLength > 0 && edit.Text.Length >= edit.MaxLength) return true;
                    edit.Text = edit.Text.Insert(edit.Cursor, typed.ToString());
                    edit.Cursor++;
                    if (EchoCharacters) _speech.Say(edit.Masked ? SpeechTable.Star : typed.ToString(), SpeechPriority.Response);
                    return true;
                }
                return false;
        }
    }

    private void EchoCursorChar(EditControl edit, bool atCursor = false)
    {
        if (!EchoCharacters || edit.Text.Length == 0) return;
        int i = edit.Cursor;
        if (i < 0 || i >= edit.Text.Length) return;
        _speech.Say(edit.Masked ? SpeechTable.Star : edit.Text[i].ToString(), SpeechPriority.Response);
    }
}
