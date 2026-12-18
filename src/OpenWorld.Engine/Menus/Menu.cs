using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Input;

namespace OpenWorld.Engine.Menus;

/// <summary>
/// Accessible flat menu — the C# menu (Phase 1 core; rendering/speech wiring in the client, Phase 2).
/// Model only: navigation, wrap, first-letter jump and boundary behaviour,
/// with every announcement routed through SpeechOutput so priority and
/// interruption behave exactly as in the previous version.
/// </summary>
public sealed class Menu
{
    public sealed record Item(string Text, string Id);

    private readonly List<Item> _items = new();
    private readonly SpeechOutput _speech;
    private readonly InputModeStack _input;

    public Menu(SpeechOutput speech, InputModeStack input)
    {
        _speech = speech;
        _input = input;
    }

    public string IntroText { get; set; } = "";
    public bool Wrap { get; set; } = true;
    public bool FirstLetterNavigation { get; set; } = true;
    public bool RepeatBoundaryItems { get; set; }

    /// <summary>-1 = nothing focused yet. Menus focus the first item on open:
    /// with nothing focused the intro announces nothing and the first arrow
    /// press has no boundary to wrap from (a real bug in the old default).</summary>
    public int FocusedIndex { get; private set; } = -1;

    public int Count => _items.Count;
    public Item? Focused => FocusedIndex >= 0 && FocusedIndex < _items.Count ? _items[FocusedIndex] : null;

    /// <summary>Raised after focus moves; the client previews (e.g. plays a sound) from this.</summary>
    public event Action<Item>? FocusChanged;

    public void Reset(string intro = "")
    {
        _items.Clear();
        IntroText = intro;
        FocusedIndex = -1;
    }

    public void Add(string text, string id)
    {
        _items.Add(new Item(text, id));
        if (_items.Count == 1) MoveFocus(0, announce: false); // focus_first_item
    }

    public void AnnounceIntro() => _speech.SayMenuOpening(IntroText, Focused?.Text ?? "");

    private void AnnounceFocused(bool withPosition)
    {
        if (Focused is null) return;
        _speech.Say(withPosition ? $"{Focused.Text}, {FocusedIndex + 1} of {_items.Count}" : Focused.Text,
                    SpeechPriority.Response);
    }

    private void MoveFocus(int index, bool announce = true)
    {
        if (_items.Count == 0) return;
        if (index < 0)
        {
            if (!Wrap) { if (RepeatBoundaryItems) AnnounceFocused(false); return; }
            index = _items.Count - 1;
        }
        else if (index >= _items.Count)
        {
            if (!Wrap) { if (RepeatBoundaryItems) AnnounceFocused(false); return; }
            index = 0;
        }
        FocusedIndex = index;
        if (announce) AnnounceFocused(false);
        FocusChanged?.Invoke(Focused!); // client plays click (or wrap) sound here
    }

    public void MoveNext() => MoveFocus(FocusedIndex + 1);
    public void MovePrevious() => MoveFocus(FocusedIndex - 1);
    public void MoveFirst() => MoveFocus(0);
    public void MoveLast() => MoveFocus(_items.Count - 1);

    /// <summary>Native hosts can choose the initial focus without speaking
    /// twice. Gesture/keyboard navigation uses the announcing methods.</summary>
    public void SetInitialFocus(int index) => MoveFocus(index, announce: false);

    /// <summary>First-letter navigation: jump to the next item starting with
    /// this letter, cycling. Returns false if no item matches.</summary>
    public bool JumpToLetter(char letter)
    {
        if (!FirstLetterNavigation || _items.Count == 0) return false;
        for (int step = 1; step <= _items.Count; step++)
        {
            int i = (FocusedIndex + step) % _items.Count;
            if (_items[i].Text.Length > 0 && char.ToUpperInvariant(_items[i].Text[0]) == char.ToUpperInvariant(letter))
            {
                MoveFocus(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Space in a menu repeats the focused item with its position —
    /// asked-for detail, which the speech rules permit even though
    /// volunteering "2 of 3" unprompted is forbidden.</summary>
    public void RepeatFocusedWithPosition() => AnnounceFocused(withPosition: true);

    /// <summary>The selected item's id, or "" if the player escaped / nothing is focused.</summary>
    public string SelectedId => Focused?.Id ?? "";
}
