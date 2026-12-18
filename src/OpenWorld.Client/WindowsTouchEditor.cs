using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenWorld.Client;

/// <summary>A small Windows input window, not a second client. It draws and
/// operates the exact same board as Android and pumps the owning game form.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsTouchEditor
{
    private const int Digitizer = 94, TouchBits = 0x03;
    private const uint PaintMessage = 0x000f, CloseMessage = 0x0010, CancelMode = 0x001f, KeyDown = 0x0100,
        Character = 0x0102, MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202, CaptureChanged = 0x0215,
        PointerMove = 0x0245, PointerDown = 0x0246, PointerUp = 0x0247, PointerCaptureChanged = 0x024c;
    private const uint RemoveMessage = 1, WindowStyle = 0x00ca0000;
    private const int DefaultPosition = unchecked((int)0x80000000);
    private const uint CenterText = 0x00000001 | 0x00000004 | 0x00000020 | 0x00000800;
    private const uint StatusText = 0x00000020 | 0x00000800 | 0x00008000;
    private readonly TouchKeyboard _keyboard;
    private readonly SpeechOutput _speech;
    private readonly ClientTypingFeedback? _feedback;
    private readonly WndProc _callback;
    private bool _cancelled, _mouse, _cancelTouch;
    private readonly HashSet<uint> _contacts = [];
    private uint? _pointer;
    private TouchKey? _highlight;

    public static bool HasTouch => (GetSystemMetrics(Digitizer) & TouchBits) != 0;

    private WindowsTouchEditor(EditControl field, SpeechOutput speech, ClientTypingFeedback? feedback)
    {
        _keyboard = new(field.Text, field.Cursor, field.Masked, field.MaxLength, field.MultiLine);
        _speech = speech;
        _feedback = feedback;
        _callback = WindowProcedure;
    }

    public static (string Text, int Cursor)? Edit(EditControl field, SpeechOutput speech, ClientTypingFeedback? feedback, Action pump)
    {
        var editor = new WindowsTouchEditor(field, speech, feedback);
        return editor.Run(field.Label, pump);
    }

    private (string Text, int Cursor)? Run(string label, Action pump)
    {
        string className = "MiropiaKeyboard" + Guid.NewGuid().ToString("N");
        nint module = GetModuleHandleW(null);
        var window = new WindowClass { Proc = _callback, Instance = module, Cursor = LoadCursorW(0, 32512), ClassName = className };
        if (RegisterClassW(ref window) == 0) { _speech.Say("The on-screen keyboard could not open."); return null; }
        nint handle = 0;
        try
        {
            handle = CreateWindowExW(0, className, "Miropia keyboard: " + label, WindowStyle,
                DefaultPosition, DefaultPosition, 820, 405, 0, 0, module, 0);
            if (handle == 0) { _speech.Say("The on-screen keyboard could not open."); return null; }
            ShowWindow(handle, 5);
            SetForegroundWindow(handle);
            _speech.Say(label + ". Slide to hear a key. Release to type it. Enter accepts. Escape cancels.");
            while (!_keyboard.Done && !_cancelled)
            {
                pump();
                while (!_keyboard.Done && !_cancelled && PeekMessageW(out var message, handle, 0, 0, RemoveMessage))
                { TranslateMessage(ref message); DispatchMessageW(ref message); }
                if (!_keyboard.Done && !_cancelled) Thread.Sleep(6);
            }
            return !_cancelled ? (_keyboard.Text, _keyboard.Cursor) : null;
        }
        finally
        {
            if (handle != 0) DestroyWindow(handle);
            UnregisterClassW(className, module);
            GC.KeepAlive(_callback);
        }
    }

    private void Explore(nint hwnd, TouchKey? key)
    {
        if (_highlight == key) return;
        _highlight = key;
        InvalidateRect(hwnd, 0, false);
        if (key is { } found) _speech.Say(found.Name);
    }

    private TouchKey? Hit(nint hwnd, Point p)
    {
        if (!GetClientRect(hwnd, out var size) || size.Right <= 0 || size.Bottom <= 48) return null;
        return _keyboard.At(p.X * TouchKeyboard.Width / size.Right, (p.Y - 48) * TouchKeyboard.Height / (size.Bottom - 48));
    }

    private void Commit(nint hwnd, TouchKey key, bool touched)
    {
        if (key.Action == TouchKeyAction.ToggleSound) _feedback?.Toggle();
        else
        {
            _feedback?.Strike(key.Action);
            string spoken = _keyboard.Press(key);
            if (!touched || key.Action is TouchKeyAction.Shift or TouchKeyAction.Symbols or TouchKeyAction.Delete ||
                spoken == "Maximum length reached") _speech.Say(spoken);
        }
        _highlight = null;
        InvalidateRect(hwnd, 0, false);
    }

    // Windows promotes primary touch to mouse messages for compatibility.
    // Keep pen/mouse input, but do not type the same touch a second time.
    private static bool PromotedTouch() => (((uint)(nuint)GetMessageExtraInfo()) & 0xffffff80) == 0xff515780;

    private static Point MousePoint(nint value)
    {
        long raw = value.ToInt64();
        return new Point { X = (short)(raw & 0xffff), Y = (short)((raw >> 16) & 0xffff) };
    }

    private nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            switch (message)
            {
                case CloseMessage: _cancelled = true; return 0;
                case PaintMessage: Draw(hwnd); return 0;
                case CancelMode: case CaptureChanged: case PointerCaptureChanged:
                    _mouse = false; _pointer = null; _contacts.Clear(); _cancelTouch = true;
                    Explore(hwnd, null); return 0;
                case PointerDown: case PointerMove: case PointerUp:
                {
                    uint id = (uint)wParam & 0xffff;
                    if (!GetPointerInfo(id, out var info) || info.Kind != 2)
                    {
                        if (message == PointerUp && _contacts.Remove(id))
                        { _pointer = null; _cancelTouch = true; Explore(hwnd, null); }
                        break;
                    }
                    if (message == PointerDown)
                    {
                        if (_contacts.Count == 0) _cancelTouch = false;
                        _contacts.Add(id);
                        if (_contacts.Count > 1) { _cancelTouch = true; _pointer = null; Explore(hwnd, null); return 0; }
                        _pointer = id;
                    }
                    if (message == PointerUp) _contacts.Remove(id);
                    if ((info.Flags & 0x8000) != 0) // POINTER_FLAG_CANCELED
                    { _cancelTouch = true; _pointer = null; Explore(hwnd, null); return 0; }
                    if (_cancelTouch || _pointer != id) return 0;
                    var screen = info.Location;
                    if (!ScreenToClient(hwnd, ref screen)) return 0;
                    if (message == PointerUp)
                    {
                        _pointer = null;
                        if (Hit(hwnd, screen) is { } key) Commit(hwnd, key, touched: true);
                        else Explore(hwnd, null);
                    }
                    else Explore(hwnd, Hit(hwnd, screen));
                    return 0;
                }
                case LeftDown:
                    if (_pointer is not null || PromotedTouch()) return 0;
                    _mouse = true; SetCapture(hwnd); Explore(hwnd, Hit(hwnd, MousePoint(lParam))); return 0;
                case MouseMove when _mouse && !PromotedTouch():
                    Explore(hwnd, Hit(hwnd, MousePoint(lParam))); return 0;
                case LeftUp when _mouse && !PromotedTouch():
                    _mouse = false;
                    if (Hit(hwnd, MousePoint(lParam)) is { } clicked) Commit(hwnd, clicked, touched: true);
                    else Explore(hwnd, null);
                    ReleaseCapture(); return 0;
                case KeyDown:
                    switch ((uint)wParam)
                    {
                        case 0x1b: _cancelled = true; return 0;
                        case 0x72: if ((lParam.ToInt64() & (1L << 30)) == 0) _feedback?.Toggle(); return 0;
                        case 0x25: _keyboard.MoveCursor(false); return 0;
                        case 0x27: _keyboard.MoveCursor(true); return 0;
                    }
                    break;
                case Character:
                    char c = (char)wParam;
                    switch (c)
                    {
                        case '\b': Commit(hwnd, new(TouchKeyAction.Delete, '\0', "Backspace", 0, 0, 0, 0), false); break;
                        case '\r': Commit(hwnd, new(TouchKeyAction.Enter, '\0', "Enter", 0, 0, 0, 0), false); break;
                        default:
                            if (!char.IsControl(c))
                            {
                                _feedback?.Physical(c == ' ' ? GameKey.Space : GameKey.None, c, false, false);
                                _speech.Say(_keyboard.Insert(c));
                                InvalidateRect(hwnd, 0, false);
                            }
                            break;
                    }
                    return 0;
            }
            return DefWindowProcW(hwnd, message, wParam, lParam);
        }
        catch (Exception)
        {
            _cancelled = true;
            return 0;
        }
    }

    private void Draw(nint hwnd)
    {
        nint dc = BeginPaint(hwnd, out var paint);
        if (dc == 0) return;
        nint background = CreateSolidBrush(0x00201917), keyBrush = CreateSolidBrush(0x00342d28), active = CreateSolidBrush(0x00a65d16);
        nint font = CreateFontW(-18, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint previousFont = font != 0 ? SelectObject(dc, font) : 0;
        try
        {
            if (!GetClientRect(hwnd, out var client)) return;
            FillRect(dc, ref client, background);
            SetBkMode(dc, 1); SetTextColor(dc, 0x00ffffff);
            var status = new Rect { Left = 12, Top = 7, Right = client.Right - 12, Bottom = 44 };
            string text = _keyboard.Display.Length > 0 ? _keyboard.Display : "Blank";
            DrawTextW(dc, text, -1, ref status, StatusText);
            double w = client.Right / TouchKeyboard.Width, h = (client.Bottom - 48) / TouchKeyboard.Height;
            if (h <= 3) return;
            foreach (var key in _keyboard.Keys)
            {
                var rect = new Rect { Left = (int)(key.X * w) + 1, Right = (int)((key.X + key.Width) * w) - 1,
                    Top = 49 + (int)(key.Y * h), Bottom = 47 + (int)((key.Y + key.Height) * h) };
                FillRect(dc, ref rect, key == _highlight ? active : keyBrush);
                string face = key.Action switch
                {
                    TouchKeyAction.Character when key.Character == '\n' => "New line",
                    TouchKeyAction.Character => char.ToUpperInvariant(key.Character).ToString(),
                    TouchKeyAction.ToggleSound => "F3",
                    _ => key.Name
                };
                DrawTextW(dc, face, -1, ref rect, CenterText);
            }
        }
        finally
        {
            if (previousFont != 0) SelectObject(dc, previousFont);
            if (font != 0) DeleteObject(font);
            DeleteObject(background); DeleteObject(keyBrush); DeleteObject(active);
            EndPaint(hwnd, ref paint);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WindowClass
    {
        public uint Style;
        [MarshalAs(UnmanagedType.FunctionPtr)] public WndProc Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Hwnd; public uint Id; public nuint W; public nint L; public uint Tick; public Point Point; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] private struct Paint { public nint Hdc; public int Erase; public Rect Rect; public int Restore, Update; public uint A, B, C, D, E, F, G, H; }
    [StructLayout(LayoutKind.Sequential)] private struct PointerInfo
    {
        public uint Kind, Id, Frame, Flags; public nint Device, Target;
        public Point Location, Himetric, Raw, RawHimetric; public uint Time, History; public int Input;
        public uint Keys; public ulong Performance; public uint ButtonChange;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern ushort RegisterClassW(ref WindowClass value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool UnregisterClassW(string name, nint instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PeekMessageW(out Message msg, nint hwnd, uint min, uint max, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool TranslateMessage(ref Message msg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DispatchMessageW(ref Message msg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint BeginPaint(nint hwnd, out Paint paint);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EndPaint(nint hwnd, ref Paint paint);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetSystemMetrics(int metric);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetMessageExtraInfo();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetPointerInfo(uint id, out PointerInfo info);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ScreenToClient(nint hwnd, ref Point p);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int FillRect(nint dc, ref Rect rect, nint brush);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int DrawTextW(nint dc, string text, int count, ref Rect rect, uint flags);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateFontW(int height, int width,
        int escapement, int orientation, int weight, uint italic, uint underline, uint strikeout, uint charset,
        uint outputPrecision, uint clippingPrecision, uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern uint SetTextColor(nint dc, uint color);
}
