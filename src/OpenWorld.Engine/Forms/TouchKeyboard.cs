using System.Globalization;

namespace OpenWorld.Engine.Forms;

public enum TouchKeyAction { Character, Space, Delete, Enter, Shift, Symbols, ToggleSound }

public readonly record struct TouchKey(TouchKeyAction Action, char Character, string Name,
    double X, double Y, double Width, double Height)
{
    public bool Contains(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>The shared keyboard and edit buffer. Screen hosts only draw keys,
/// map contact points into board coordinates, and play speech/feedback.</summary>
public sealed class TouchKeyboard
{
    public const double Width = 12, Height = 5;
    private readonly bool _masked;
    private readonly int _maxLength;
    private readonly bool _multiline;
    private TouchKey[] _keys = [];
    public string Text { get; private set; }
    public int Cursor { get; private set; }
    public bool Shifted { get; private set; }
    public bool Symbols { get; private set; }
    public bool Done { get; private set; }
    public IReadOnlyList<TouchKey> Keys => _keys;
    public string Display => _masked ? new string('•', new StringInfo(Text).LengthInTextElements) : Text;
    public bool Masked => _masked;

    public TouchKeyboard(string original = "", int cursor = -1, bool masked = false, int maxLength = 0, bool multiline = false)
    {
        Text = original;
        int end = cursor < 0 ? original.Length : Math.Clamp(cursor, 0, original.Length);
        Cursor = end;
        if (end > 0 && end < original.Length && char.IsLowSurrogate(original[end]) && char.IsHighSurrogate(original[end - 1])) Cursor--;
        _masked = masked;
        _maxLength = maxLength;
        _multiline = multiline;
        UpdateKeys();
    }

    public TouchKey? At(double x, double y)
    {
        foreach (TouchKey key in _keys) if (key.Contains(x, y)) return key;
        return null;
    }

    private static string Name(char c) => c switch
    {
        '.' => "period", ',' => "comma", '@' => "at sign", '\\' => "backslash", '/' => "slash", '-' => "dash",
        '_' => "underscore", ':' => "colon", ';' => "semicolon", '\'' => "apostrophe", '"' => "quote",
        '+' => "plus", '=' => "equals", '!' => "exclamation mark", '?' => "question mark", '#' => "number sign",
        '<' => "less than", '>' => "greater than", '(' => "left parenthesis", ')' => "right parenthesis",
        '[' => "left bracket", ']' => "right bracket", '*' => "asterisk", '&' => "ampersand", '%' => "percent",
        '^' => "caret", '$' => "dollar", '~' => "tilde", '`' => "grave accent", '|' => "vertical bar",
        '{' => "left brace", '}' => "right brace", _ => c.ToString()
    };

    private void UpdateKeys()
    {
        var keys = new List<TouchKey>(45);
        void Row(string chars, double x, int y)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                keys.Add(new(TouchKeyAction.Character, c, Name(c), x + i, y, 1, 1));
            }
        }
        if (Symbols)
        {
            Row("!@#$%^&*()", 0, 0);
            Row("-_=+[]{}\\|", 0, 1);
            Row("`~;:'\"<>?", .5, 2);
            Row("0123456/.", 1.15, 3);
        }
        else
        {
            Row(Shifted ? "!@#$%^&*()" : "1234567890", 0, 0);
            Row(Shifted ? "QWERTYUIOP" : "qwertyuiop", 0, 1);
            Row(Shifted ? "ASDFGHJKL" : "asdfghjkl", .5, 2);
            Row(Shifted ? "ZXCVBNM<>" : "zxcvbnm,.", 1.15, 3);
        }
        keys.Add(new(TouchKeyAction.Delete, '\0', "Backspace", 10.15, 0, 1.85, 1));
        keys.Add(new(TouchKeyAction.Enter, '\0', "Enter", 10.15, 1, 1.85, 3));
        keys.Add(new(TouchKeyAction.Shift, '\0', Shifted ? "Shift on" : "Shift", 0, 3, 1.15, 1));
        keys.Add(new(TouchKeyAction.Symbols, '\0', Symbols ? "Letters" : "Symbols", 0, 4, 2.4, 1));
        keys.Add(new(TouchKeyAction.Space, ' ', "Space", 3, 4, 6, 1));
        if (_multiline && Symbols) keys.Add(new(TouchKeyAction.Character, '\n', "New line", 9.6, 4, 2.4, 1));
        else keys.Add(new(TouchKeyAction.ToggleSound, '\0', "F3. Keyboard sounds", 9.6, 4, 2.4, 1));
        _keys = keys.ToArray();
    }

    /// <summary>Returns a short press acknowledgement or empty. A protected
    /// field never says or reveals the string it contains.</summary>
    public string Press(TouchKey key)
    {
        if (Done) return "";
        switch (key.Action)
        {
            case TouchKeyAction.Shift:
                if (Symbols) Symbols = false;
                Shifted = !Shifted;
                UpdateKeys();
                return Shifted ? "Shift on" : "Shift off";
            case TouchKeyAction.Symbols:
                Symbols = !Symbols;
                Shifted = false;
                UpdateKeys();
                return Symbols ? "Symbols" : "Letters";
            case TouchKeyAction.Delete: return Backspace();
            case TouchKeyAction.Enter: Done = true; return "";
            case TouchKeyAction.Space:
            case TouchKeyAction.Character:
                string response = Insert(key.Character);
                if (Shifted) { Shifted = false; UpdateKeys(); }
                return response;
            default: return "";
        }
    }

    public string Insert(char c)
    {
        if (Done || (char.IsControl(c) && !(_multiline && c == '\n')) || char.IsSurrogate(c)) return "";
        if (_maxLength > 0 && Text.Length >= _maxLength) return "Maximum length reached";
        Text = Text.Insert(Cursor++, c.ToString());
        return _masked ? "star" : c == ' ' ? "Space" : c == '\n' ? "New line" : Name(c);
    }

    public void MoveCursor(bool next)
    {
        int[] starts = StringInfo.ParseCombiningCharacters(Text);
        Cursor = next ? starts.FirstOrDefault(i => i > Cursor, Text.Length) : starts.LastOrDefault(i => i < Cursor, 0);
    }

    public string Backspace()
    {
        if (Cursor == 0) return "Nothing to delete";
        int old = Cursor;
        MoveCursor(false);
        Text = Text.Remove(Cursor, old - Cursor);
        return "Deleted";
    }
}
