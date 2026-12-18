using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;

namespace OpenWorld.Client;

internal sealed class SdlTouchBoard(EditControl source, SpeechOutput speech, ClientTypingFeedback? feedback)
{
    private readonly TouchKeyboard _board = new(source.Text, source.Cursor, source.Masked, source.MaxLength, source.MultiLine);
    private readonly HashSet<long> _fingers = [];
    private long? _active;
    private TouchKey? _highlight;
    private bool _dirty = true, _cancelled, _multi, _mouse;
    internal bool Done => _cancelled || _board.Done;
    internal (string Text, int Cursor)? Result => _cancelled ? null : (_board.Text, _board.Cursor);

    internal void CancelContacts()
    {
        _fingers.Clear(); _active = null; _multi = false; _mouse = false;
        Highlight(null);
    }

    internal void Redraw() => _dirty = true;

    internal void Key(DesktopKeyEvent input)
    {
        if (Done || input.Alt || input.Control) return;
        speech.InterruptForInput();
        switch (input.Key)
        {
            case GameKey.Escape: _cancelled = true; break;
            case GameKey.Enter: Commit(_board.Keys.First(k => k.Action == TouchKeyAction.Enter), false); break;
            case GameKey.Backspace: Commit(_board.Keys.First(k => k.Action == TouchKeyAction.Delete), false); break;
            case GameKey.Left: _board.MoveCursor(false); break;
            case GameKey.Right: _board.MoveCursor(true); break;
            default:
                if (input.Typed != '\0')
                {
                    feedback?.Physical(input.Key, input.Typed, false, false);
                    speech.Say(_board.Insert(input.Typed));
                }
                break;
        }
        _dirty = true;
    }

    internal void Pointer(int phase, long id, bool finger, double x, double y, int width, int height)
    {
        if (Done) return;
        var hit = width > 0 && height > 48 ? _board.At(x * TouchKeyboard.Width / width,
            (y - 48) * TouchKeyboard.Height / (height - 48)) : null;
        if (!finger)
        {
            if (_fingers.Count > 0) return;
            if (phase == 0) { _mouse = true; Highlight(hit); }
            else if (_mouse && phase == 1) Highlight(hit);
            else if (_mouse && phase == 2) { _mouse = false; if (hit is { } key) Commit(key, true); Highlight(null); }
            return;
        }
        if (phase == 0)
        {
            _fingers.Add(id);
            if (_fingers.Count == 1) { _multi = false; _active = id; Highlight(hit); }
            else { _multi = true; _active = null; Highlight(null); }
        }
        else if (phase == 1 && !_multi && _active == id) Highlight(hit);
        else if (phase == 2)
        {
            if (!_multi && _active == id && hit is { } key) Commit(key, true);
            _fingers.Remove(id);
            if (_active == id) { _active = null; Highlight(null); }
        }
    }

    private void Highlight(TouchKey? key)
    {
        if (_highlight == key) return;
        _highlight = key; _dirty = true;
        if (key is { } found) speech.Say(found.Name);
    }

    private void Commit(TouchKey key, bool pointer)
    {
        if (key.Action == TouchKeyAction.ToggleSound) feedback?.Toggle();
        else
        {
            feedback?.Strike(key.Action);
            string result = _board.Press(key);
            if (!pointer || _board.Masked || key.Action is TouchKeyAction.Shift or TouchKeyAction.Symbols or TouchKeyAction.Delete ||
                result == "Maximum length reached") speech.Say(result);
        }
        _dirty = true;
    }

    internal void Draw(int width, int height, Action<int, int, int, int, uint> fill)
    {
        if (!_dirty || width <= 0 || height <= 48) return;
        _dirty = false;
        fill(0, 0, width, height, 0x161B22);
        string status = _board.Display.Replace('\n', ' ');
        if (status.Length == 0) status = "Blank";
        else if (status.Length > (width - 20) / 12) status = status[^Math.Max(1, (width - 20) / 12)..];
        Label(status, 10, 6, width - 20, 36, fill, center: false);
        double sx = width / TouchKeyboard.Width, sy = (height - 48) / TouchKeyboard.Height;
        foreach (var key in _board.Keys)
        {
            int x = (int)(key.X * sx) + 2, y = 50 + (int)(key.Y * sy);
            int w = (int)((key.X + key.Width) * sx) - x - 2, h = 46 + (int)((key.Y + key.Height) * sy) - y;
            if (w <= 0 || h <= 0) continue;
            fill(x, y, w, h, _highlight == key ? 0x135E95u : 0x314358u);
            string text = key.Action switch
            {
                TouchKeyAction.Character when key.Character != '\n' => key.Character.ToString(),
                TouchKeyAction.Delete => "BACK",
                TouchKeyAction.ToggleSound => "SOUND",
                _ => key.Name
            };
            Label(text, x, y, w, h, fill);
        }
    }

    private static void Label(string text, int x, int y, int w, int h, Action<int, int, int, int, uint> fill, bool center = true)
    {
        if (text.Length == 0) return;
        int scale = Math.Min(center ? 3 : 2, Math.Min((w - 4) / (text.Length * 6), h / 9));
        if (scale < 1) return;
        if (center) x += (w - text.Length * 6 * scale) / 2;
        y += (h - 7 * scale) / 2;
        foreach (char c in text)
        {
            var glyph = SdlBoardFont.Glyph(c);
            for (int row = 0; row < 7; row++)
            {
                int pattern = (Hex(glyph[row * 2]) << 4) | Hex(glyph[row * 2 + 1]);
                for (int col = 0; col < 5; col++)
                    if ((pattern & (16 >> col)) != 0) fill(x + col * scale, y + row * scale, scale, scale, 0xF3F6FA);
            }
            x += 6 * scale;
        }
    }

    private static int Hex(char digit) => digit <= '9' ? digit - '0' : digit - 'A' + 10;
}
