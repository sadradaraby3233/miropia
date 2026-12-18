using Android.App;
using Android.Content;
using Android.Views;
using AccessibilityManager = Android.Views.Accessibility.AccessibilityManager;
using Android.Widget;
using OpenWorld.Client;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;
using Menu = OpenWorld.Engine.Menus.Menu;
using System.Collections.Concurrent;

namespace OpenWorld.AndroidApp;

/// <summary>Native dialog controls run on the UI thread. Callbacks update
/// the engine model on its session thread, alongside game/network pumping.</summary>
internal sealed class AndroidPresentation : IClientPresentation, IDisposable
{
    private readonly Activity host;
    private readonly SpeechOutput speech;
    private readonly CancellationToken cancel;
    private readonly AccessibilityManager? _accessibility;
    private readonly AccessibilityListener? _accessibilityListener;
    private volatile bool _touchExploration;
    public Action<bool>? AccessibilityChanged { get; set; }

    internal AndroidPresentation(Activity host, SpeechOutput speech, CancellationToken cancel)
    {
        this.host = host; this.speech = speech; this.cancel = cancel;
        _accessibility = host.GetSystemService(Context.AccessibilityService) as AccessibilityManager;
        if (_accessibility is not null)
        {
            _accessibilityListener = new AccessibilityListener(RefreshAccessibility);
            _accessibility.AddTouchExplorationStateChangeListener(_accessibilityListener);
            _accessibility.AddAccessibilityStateChangeListener(_accessibilityListener);
            RefreshAccessibility();
        }
    }

    private sealed class AccessibilityListener(Action changed) : Java.Lang.Object,
        AccessibilityManager.ITouchExplorationStateChangeListener, AccessibilityManager.IAccessibilityStateChangeListener
    {
        public void OnTouchExplorationStateChanged(bool enabled) => changed();
        public void OnAccessibilityStateChanged(bool enabled) => changed();
    }

    internal void RefreshAccessibility()
    {
        bool enabled = _accessibility?.IsTouchExplorationEnabled == true;
        if (!enabled && _accessibility?.IsEnabled == true)
        {
            enabled = _accessibility.GetEnabledAccessibilityServiceList(global::Android.AccessibilityServices.FeedbackFlags.Spoken)?
                .Any(service => service.Id?.StartsWith("com.google.android.marvin.talkback/", StringComparison.Ordinal) == true) == true;
        }
        if (enabled == _touchExploration) return;
        _worldInput.SetPaused(WorldInputBuffer.Pause.Accessibility, enabled);
        _touchExploration = enabled;
        AccessibilityChanged?.Invoke(enabled);
    }

    public void Dispose()
    {
        if (_accessibility is null || _accessibilityListener is null) return;
        _accessibility.RemoveTouchExplorationStateChangeListener(_accessibilityListener);
        _accessibility.RemoveAccessibilityStateChangeListener(_accessibilityListener);
        _accessibilityListener.Dispose();
    }

    private readonly WorldInputBuffer _worldInput = new();
    private int _pumping;
    private int _modalDepth;
    public bool PumpingScreen => _pumping > 0;
    public bool UsesNativeChoices => true;
    public bool UsesInventoryGestures => true;
    public bool ModalOpen => Volatile.Read(ref _modalDepth) > 0;
    public Func<bool, string>? AdjustMenuMusic { get; set; }
    public ClientTypingFeedback? TypingFeedback { get; set; }
    public const string TalkBackPrompt = "Miropia speaks for itself. Turn off TalkBack to play.";
    public bool TouchExploration => _touchExploration;

    internal int WorldInputEpoch => _worldInput.Epoch;
    internal void SetBackground(bool background) => _worldInput.SetPaused(WorldInputBuffer.Pause.Background, background);

    public void Input(ClientInput input)
    {
        if (!cancel.IsCancellationRequested) _worldInput.Add(input);
    }

    public void RequestTypingToggle() => Input(new(GameKey.None, ToggleKeyboardSounds: true));

    public bool ReleaseInterruptedDuck() => _worldInput.ReleaseInterruptedDuck();

    public bool TryRead(out ClientInput input)
    {
        cancel.ThrowIfCancellationRequested();
        return _worldInput.TryRead(out input);
    }

    private void Wait<T>(ConcurrentQueue<T> input, Action<T> handle, Action pump, Func<bool> done)
    {
        while (!done())
        {
            cancel.ThrowIfCancellationRequested();
            _pumping++;
            try { pump(); }
            finally { _pumping--; }
            if (input.TryDequeue(out var next)) handle(next);
            else Thread.Sleep(8);
        }
    }

    private void Modal(Action show, Action dismiss, Action wait)
    {
        if (Interlocked.Increment(ref _modalDepth) == 1) _worldInput.SetPaused(WorldInputBuffer.Pause.Modal, true);
        try { host.RunOnUiThread(show); wait(); }
        finally
        {
            host.RunOnUiThread(dismiss);
            if (Interlocked.Decrement(ref _modalDepth) == 0) _worldInput.SetPaused(WorldInputBuffer.Pause.Modal, false);
        }
    }

    public void Dlg(string message, Action pump, string sound = "") => Choose(message, ["OK"], pump);

    public string AskText(string title, string prompt, Action pump, string preset = "")
    {
        var form = new AudioForm(speech) { Title = title };
        var text = form.AddEdit(prompt, preset);
        var ok = form.AddButton("OK", isDefault: true);
        form.AddButton("Cancel", isCancel: true);
        RunForm(form, pump);
        return form.Pressed == ok ? text.Text : "";
    }

    public int Choose(string title, List<string> labels, Action pump, int initialIndex = 0, Func<bool>? keepOpen = null) =>
        Browse(title, labels, pump, initialIndex, keepOpen, null, null);

    public void PreviewChoices(string title, List<string> labels, Action pump, Func<int, bool> preview, Action stop, Func<bool>? keepOpen) =>
        Browse(title, labels, pump, 0, keepOpen, preview, stop);

    public void BrowseInventory(Func<IReadOnlyList<string>> labels, Action<int, InventoryHand> equip, Action pump, Func<bool> keepOpen) =>
        Browse("Inventory", labels(), pump, 0, keepOpen, null, null, labels, equip);

    private static MenuGesture? MenuKey(Keycode key) => key switch
    {
        Keycode.DpadUp => MenuGesture.Previous, Keycode.DpadDown => MenuGesture.Next,
        Keycode.DpadLeft or Keycode.MoveHome => MenuGesture.First, Keycode.DpadRight or Keycode.MoveEnd => MenuGesture.Last,
        Keycode.Enter or Keycode.DpadCenter => MenuGesture.Select, Keycode.Space => MenuGesture.Repeat,
        Keycode.PageUp => MenuGesture.Louder, Keycode.PageDown => MenuGesture.Quieter,
        Keycode.Back or Keycode.Escape => MenuGesture.Back, _ => null
    };

    private int Browse(string title, IReadOnlyList<string> labels, Action pump, int initialIndex,
        Func<bool>? keepOpen, Func<int, bool>? preview, Action? stop,
        Func<IReadOnlyList<string>>? refresh = null, Action<int, InventoryHand>? equip = null)
    {
        if (labels.Count == 0 || keepOpen?.Invoke() == false) return -1;
        var events = new ConcurrentQueue<MenuGesture>();
        AlertDialog? dialog = null;
        MenuGestureSurface? surface = null;
        int? outcome = null;
        bool inventory = equip is not null;
        Menu BuildMenu(IReadOnlyList<string> items, int focus)
        {
            var result = new Menu(speech, new InputModeStack()) { IntroText = title };
            foreach (string label in items) result.Add(label, "");
            result.SetInitialFocus(Math.Clamp(focus, 0, items.Count - 1));
            return result;
        }
        var menu = BuildMenu(labels, initialIndex);
        bool wasExploring = TouchExploration;
        void UpdateLabel()
        {
            string label = wasExploring ? TalkBackPrompt : menu.Focused?.Text ?? "";
            host.RunOnUiThread(() => { if (surface is not null) surface.Text = label; });
        }
        long nextAccessibilityCheck = 0;
        void PumpMenu()
        {
            pump();
            if (refresh?.Invoke() is { Count: > 0 } updated && !labels.SequenceEqual(updated))
            {
                string focused = menu.Focused?.Text ?? "";
                int sameItem = Array.IndexOf(updated.ToArray(), focused);
                menu = BuildMenu(updated, sameItem >= 0 ? sameItem : menu.FocusedIndex);
                labels = updated;
                UpdateLabel();
            }
            long now = Environment.TickCount64;
            if (now < nextAccessibilityCheck) return;
            nextAccessibilityCheck = now + 350;
            bool exploring = TouchExploration;
            if (exploring == wasExploring) return;
            wasExploring = exploring;
            events.Clear();
            UpdateLabel();
            if (exploring) speech.Say(TalkBackPrompt, SpeechPriority.Critical);
            else menu.AnnounceIntro();
        }
        if (wasExploring) speech.Say(TalkBackPrompt, SpeechPriority.Critical);
        else menu.AnnounceIntro();
        try
        {
            Modal(() =>
            {
                if (cancel.IsCancellationRequested || host.IsFinishing) { events.Enqueue(MenuGesture.Back); return; }
                var layout = Column();
                surface = new MenuGestureSurface(host, () => TouchExploration, events.Enqueue, inventory);
                layout.AddView(surface);
                var hints = new TextView(host) { Text = inventory
                    ? "Swipe up or down to browse. Swipe left or right to hold the item. Two fingers up or down go to first or last. Tap to repeat. Double-tap to close."
                    : "Swipe to browse. Tap to repeat. Double-tap to choose.", TextSize = 14 };
                layout.AddView(hints);
                dialog = new AlertDialog.Builder(host)!.SetTitle(title)!.SetView(layout)!
                    .SetNegativeButton("Back", (_, _) => events.Enqueue(MenuGesture.Back))!.Create()!;
                dialog.SetCanceledOnTouchOutside(false);
                dialog.CancelEvent += (_, _) => events.Enqueue(MenuGesture.Back);
                dialog.KeyPress += (_, e) =>
                {
                    if (e.KeyCode == Keycode.F3 && e.Event?.IsShiftPressed != true)
                    {
                        if (e.Event?.Action == KeyEventActions.Up && !TouchExploration)
                            events.Enqueue(MenuGesture.ToggleKeyboardSound);
                        e.Handled = true;
                        return;
                    }
                    if (MenuKey(e.KeyCode) is { } gesture)
                    {
                        if (e.Event?.Action == KeyEventActions.Up) events.Enqueue(inventory && gesture == MenuGesture.Select ? MenuGesture.Back : gesture);
                        e.Handled = true;
                    }
                };
                dialog.Show();
                surface.RequestFocus();
                UpdateLabel();
            }, () => dialog?.Dismiss(), () => Wait(events, action =>
            {
                if (action == MenuGesture.Back) { outcome = -1; return; }
                if (TouchExploration) return;
                switch (action)
                {
                    case MenuGesture.Previous: stop?.Invoke(); menu.MovePrevious(); break;
                    case MenuGesture.Next: stop?.Invoke(); menu.MoveNext(); break;
                    case MenuGesture.First: stop?.Invoke(); menu.MoveFirst(); break;
                    case MenuGesture.Last: stop?.Invoke(); menu.MoveLast(); break;
                    case MenuGesture.Repeat: menu.RepeatFocusedWithPosition(); break;
                    case MenuGesture.EquipLeft:
                    case MenuGesture.EquipRight:
                        equip?.Invoke(menu.FocusedIndex, action == MenuGesture.EquipLeft ? InventoryHand.Left : InventoryHand.Right);
                        break;
                    case MenuGesture.ToggleKeyboardSound: TypingFeedback?.Toggle(); break;
                    case MenuGesture.Select:
                        if (preview is null) outcome = menu.FocusedIndex;
                        else { stop?.Invoke(); if (!preview(menu.FocusedIndex)) speech.Say("This sound is unavailable."); }
                        break;
                    case MenuGesture.Louder:
                    case MenuGesture.Quieter:
                        if (AdjustMenuMusic is not null) speech.Say(AdjustMenuMusic(action == MenuGesture.Louder));
                        break;
                }
                UpdateLabel();
            }, PumpMenu, () => outcome is not null || keepOpen?.Invoke() == false));
        }
        finally { stop?.Invoke(); }
        return outcome ?? -1;
    }

    public void RunForm(AudioForm form, Action pump)
    {
        while (!form.Done && form.Controls.Count > 0)
        {
            var labels = form.Controls.Select(control => control switch
            {
                ButtonControl button => button.Label,
                EditControl edit when edit.Masked => edit.Label + (edit.Text.Length > 0 ? ", protected" : ", protected, blank"),
                _ => control.Announce(form.SpeechTable)
            }).ToList();
            string title = form.Title.Length > 0 ? form.Title : "Miropia";
            string validation = form.TakeValidationMessage();
            if (validation.Length > 0) title = validation + " " + title;
            int chosen = Choose(title, labels, pump, Math.Max(0, form.FocusIndex));
            if (chosen < 0) { form.Handle(GameKey.Escape); return; }
            FormControl control = form.Controls[chosen];
            form.Focus(control, announce: false);
            switch (control)
            {
                case ButtonControl button:
                    form.Handle(button.IsCancel ? GameKey.Escape : GameKey.Enter);
                    break;
                case EditControl edit when edit.ReadOnly:
                    Dlg(edit.Text.Length > 0 ? edit.Text : edit.Label + ", blank.", pump);
                    break;
                case EditControl edit:
                    if (Edit(edit.Label, edit.Text, edit.Cursor, edit.Masked, edit.MaxLength, edit.MultiLine, pump) is { } value)
                    { edit.Text = value.Text; edit.Cursor = value.Cursor; }
                    break;
                case ComboControl combo:
                    var items = combo.Items.Prepend("Type a value").ToList();
                    int suggestion = items.Count == 1 ? 0 : Choose(combo.Label, items, pump);
                    if (suggestion == 0 && Edit(combo.Label, combo.Text, -1, false, 0, false, pump) is { } typed)
                        combo.Text = typed.Text;
                    else if (suggestion > 0) { combo.ItemIndex = suggestion - 1; combo.Text = combo.Items[combo.ItemIndex]; }
                    break;
                case CheckBoxControl:
                    form.Handle(GameKey.Space);
                    break;
                case ListControl list:
                    int pick = Choose(list.Label, [.. list.Items], pump, Math.Max(0, list.SelectedIndex));
                    if (pick >= 0) form.Select(list, pick);
                    break;
                case RadioControl radio:
                    form.Select(radio);
                    break;
                case SliderControl slider:
                    AdjustSlider(form, slider, pump);
                    break;
            }
        }
    }

    private void AdjustSlider(AudioForm form, SliderControl slider, Action pump)
    {
        while (true)
        {
            int option = Choose(slider.Announce(form.SpeechTable), ["Increase", "Decrease", "Minimum", "Maximum", "Done"], pump);
            if (option < 0 || option == 4) return;
            form.SetSlider(slider, option switch
            {
                0 => slider.Value + slider.Step, 1 => slider.Value - slider.Step,
                2 => slider.Min, _ => slider.Max
            });
        }
    }

    private readonly record struct KeyboardEvent(TouchKey? Key, bool Explore = false, bool Cancel = false,
        GameKey Physical = GameKey.None, char Character = '\0', bool Control = false, bool Alt = false);

    internal (string Text, int Cursor)? Edit(string title, string original, int cursor, bool masked, int maxLength,
        bool multiline, Action pump)
    {
        var keyboard = new TouchKeyboard(original, cursor, masked, maxLength, multiline);
        var events = new ConcurrentQueue<KeyboardEvent>();
        AlertDialog? dialog = null;
        TouchKeyboardView? board = null;
        TextView? display = null;
        bool cancelled = false, exploring = TouchExploration;
        long nextCheck = 0;
        void Update()
        {
            var keys = keyboard.Keys.ToArray();
            string value = exploring ? TalkBackPrompt : keyboard.Display.Length == 0 ? "Blank" : keyboard.Display;
            host.RunOnUiThread(() => { board?.UpdateKeys(keys); if (display is not null) display.Text = value; });
        }
        void PumpEdit()
        {
            pump();
            long at = Environment.TickCount64;
            if (at < nextCheck) return;
            nextCheck = at + 350;
            bool nowExploring = TouchExploration;
            if (nowExploring == exploring) return;
            exploring = nowExploring;
            events.Clear();
            Update();
            speech.Say(exploring ? TalkBackPrompt : title + ". Slide to hear a key. Release to type it.");
        }
        speech.Say(exploring ? TalkBackPrompt : title + ". Slide to hear a key. Release to type it.");
        Modal(() =>
        {
            if (cancel.IsCancellationRequested || host.IsFinishing) { events.Enqueue(new(null, Cancel: true)); return; }
            var column = Column();
            display = new TextView(host) { Text = exploring ? TalkBackPrompt : keyboard.Display, TextSize = 19 };
            display.SetMinimumHeight(Dp(40));
            column.AddView(display);
            board = new TouchKeyboardView(host, keyboard.Keys, () => TouchExploration,
                key => events.Enqueue(new(key, Explore: true)), key => events.Enqueue(new(key)));
            column.AddView(board);
            dialog = new AlertDialog.Builder(host)!.SetTitle(title)!.SetView(column)!
                .SetNegativeButton("Cancel", (_, _) => events.Enqueue(new(null, Cancel: true)))!.Create()!;
            dialog.SetCanceledOnTouchOutside(false);
            dialog.CancelEvent += (_, _) => events.Enqueue(new(null, Cancel: true));
            dialog.KeyPress += (_, e) =>
            {
                if (e.Event is not { } hardware || e.KeyCode == Keycode.Back) return;
                e.Handled = true;
                if (hardware.Action != KeyEventActions.Up) return;
                var mapped = e.KeyCode switch
                {
                    Keycode.F3 => GameKey.F3, Keycode.Enter or Keycode.DpadCenter => GameKey.Enter,
                    Keycode.Del => GameKey.Backspace, Keycode.DpadLeft => GameKey.Left,
                    Keycode.DpadRight => GameKey.Right, Keycode.Escape => GameKey.Escape, _ => GameKey.None
                };
                var unicode = hardware.UnicodeChar;
                events.Enqueue(new(null, Cancel: mapped == GameKey.Escape, Physical: mapped,
                    Character: unicode <= char.MaxValue && unicode >= 32 ? (char)unicode : '\0',
                    Control: hardware.IsCtrlPressed, Alt: hardware.IsAltPressed));
            };
            dialog.Show();
            board.RequestFocus();
            Update();
        }, () => dialog?.Dismiss(), () => Wait(events, e =>
        {
            if (e.Cancel) { cancelled = true; return; }
            if (TouchExploration) return;
            if (e.Explore && e.Key is { } preview)
            {
                speech.Say(preview.Name);
                return;
            }
            if (e.Key is { } pressed)
            {
                if (pressed.Action == TouchKeyAction.ToggleSound) TypingFeedback?.Toggle();
                else
                {
                    TypingFeedback?.Strike(pressed.Action);
                    string feedback = keyboard.Press(pressed);
                    if (pressed.Action is TouchKeyAction.Shift or TouchKeyAction.Symbols or TouchKeyAction.Delete ||
                        feedback == "Maximum length reached") speech.Say(feedback);
                }
            }
            else if (!e.Control && !e.Alt)
            {
                switch (e.Physical)
                {
                    case GameKey.F3: TypingFeedback?.Toggle(); break;
                    case GameKey.Enter:
                        TypingFeedback?.Strike(TouchKeyAction.Enter);
                        keyboard.Press(new(TouchKeyAction.Enter, '\0', "Enter", 0, 0, 0, 0));
                        break;
                    case GameKey.Backspace: TypingFeedback?.Strike(TouchKeyAction.Delete); speech.Say(keyboard.Backspace()); break;
                    case GameKey.Left: keyboard.MoveCursor(false); break;
                    case GameKey.Right: keyboard.MoveCursor(true); break;
                    default:
                        if (e.Character >= ' ')
                        {
                            TypingFeedback?.Physical(e.Character == ' ' ? GameKey.Space : GameKey.None, e.Character, false, false);
                            speech.Say(keyboard.Insert(e.Character));
                        }
                        break;
                }
            }
            Update();
        }, PumpEdit, () => keyboard.Done || cancelled));
        return keyboard.Done && !cancelled ? (keyboard.Text, keyboard.Cursor) : null;
    }

    internal LinearLayout Column()
    {
        var column = new LinearLayout(host) { Orientation = Orientation.Vertical };
        column.SetPadding(Dp(16), Dp(8), Dp(16), Dp(12));
        return column;
    }
    internal int Dp(float dp) => (int)Math.Round(dp * (host.Resources?.DisplayMetrics?.Density ?? 1));
    internal Button Button(string label, Action clicked)
    {
        var button = new Button(host) { Text = label };
        button.SetMinimumHeight(Dp(48));
        button.SetAllCaps(false);
        button.Click += (_, _) => clicked();
        return button;
    }
    internal ScrollView Scroll(View body)
    {
        var scroll = new ScrollView(host) { FillViewport = false };
        scroll.AddView(body);
        return scroll;
    }
}
