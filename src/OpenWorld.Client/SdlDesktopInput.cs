using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Engine.Input;

namespace OpenWorld.Client;

// SDL2 video and input are kept on the game/main thread. The stereo
// backend owns its own SDL audio subsystem reference.
public sealed class SdlDesktopInput : IDesktopInput, IDisposable
{
    private const uint Video = 0x20, QuitEvent = 0x100, WindowEvent = 0x200,
        KeyDown = 0x300, KeyUp = 0x301, TextInput = 0x303,
        MouseMove = 0x400, MouseDown = 0x401, MouseUp = 0x402,
        FingerDown = 0x700, FingerUp = 0x701, FingerMove = 0x702;
    private const byte Expose = 3, Resized = 5, SizeChanged = 6, FocusGained = 12, FocusLost = 13, Close = 14;
    private const int ScancodeMask = 1 << 30;
    private const int Centered = 0x2fff0000;
    private readonly Queue<DesktopKeyEvent> _pending = new();
    private readonly uint _windowId;
    private nint _window, _renderer;
    private SdlTouchBoard? _board;
    private bool _video, _focused;
    private ushort _modifiers;
    public Action? ToggleKeyboardSounds { get; set; }

    public SdlDesktopInput(string title)
    {
        if (Native.InitSubSystem(Video) != 0) throw new InvalidOperationException(Native.Error());
        _video = true;
        try
        {
            _window = Native.CreateWindow(title, Centered, Centered, 820, 460, 0x8 | 0x20);
            if (_window == 0) throw new InvalidOperationException(Native.Error());
            _windowId = Native.GetWindowId(_window);
            Native.SetWindowMinimumSize(_window, 520, 300);
            Native.StartTextInput();
        }
        catch { Dispose(); throw; }
    }

    internal void Show()
    {
        Native.ShowWindow(_window);
        Native.RaiseWindow(_window); // Request keyboard focus once, at launch.
        _focused = Native.GetKeyboardFocus() == _window;
    }

    public bool TryRead(out DesktopKeyEvent input)
    {
        PumpEvents();
        return _pending.TryDequeue(out input);
    }

    internal bool HasTouch => Native.GetNumTouchDevices() > 0;

    internal (string Text, int Cursor)? Edit(EditControl source, SpeechOutput speech, ClientTypingFeedback? feedback, Action pump)
    {
        if (_renderer == 0) _renderer = Native.CreateRenderer(_window, -1, 1);
        if (_renderer == 0) { speech.Say("The on-screen keyboard could not open."); return null; }
        var board = new SdlTouchBoard(source, speech, feedback);
        _board = board;
        try
        {
            speech.Say(source.Label + ". Touch or click a key. Enter accepts. Escape cancels.");
            DrawBoard();
            while (!board.Done)
            {
                pump();
                if (TryRead(out var input)) board.Key(input);
                else if (!board.Done) Thread.Sleep(5);
            }
            return board.Result;
        }
        finally
        {
            _board = null;
            Native.CaptureMouse(0);
            Native.SetRenderDrawColor(_renderer, 0, 0, 0, 255);
            Native.RenderClear(_renderer);
            Native.RenderPresent(_renderer);
        }
    }

    private void DrawBoard()
    {
        if (_board is not { Done: false } board) return;
        Native.GetWindowSize(_window, out int width, out int height);
        bool changed = false;
        board.Draw(width, height, (x, y, w, h, rgb) =>
        {
            changed = true;
            var rect = new Rect { X = x, Y = y, W = w, H = h };
            Native.SetRenderDrawColor(_renderer, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            Native.RenderFillRect(_renderer, ref rect);
        });
        if (changed) Native.RenderPresent(_renderer);
    }

    public void PumpEvents()
    {
        // Bounded polling keeps the game/audio loop live if input floods.
        for (int n = 0; n < 64 && Native.PollEvent(out var e) != 0; n++)
        {
            if (e.Type == QuitEvent) throw new SdlWindowClosedException();
            if (e.Type is FingerDown or FingerUp or FingerMove)
            {
                if (e.TouchId != -1 && e.FingerWindowId == _windowId && _board is { } board)
                {
                    Native.GetWindowSize(_window, out int w, out int h);
                    board.Pointer(e.Type == FingerDown ? 0 : e.Type == FingerMove ? 1 : 2,
                        e.FingerId, true, e.FingerX * w, e.FingerY * h, w, h);
                }
                continue;
            }
            if (e.WindowId != _windowId) continue;
            if (e.Type is MouseDown or MouseUp or MouseMove)
            {
                if (_board is { } board && e.MouseId != uint.MaxValue && (e.Type == MouseMove || e.MouseButton == 1))
                {
                    if (e.Type != MouseMove) Native.CaptureMouse(e.Type == MouseDown ? 1 : 0);
                    Native.GetWindowSize(_window, out int w, out int h);
                    board.Pointer(e.Type == MouseDown ? 0 : e.Type == MouseMove ? 1 : 2, 0, false, e.MouseX, e.MouseY, w, h);
                }
                continue;
            }
            if (e.Type == WindowEvent)
            {
                if (e.WindowKind == Close) throw new SdlWindowClosedException();
                if (e.WindowKind == FocusGained) _focused = true;
                if (e.WindowKind == FocusLost)
                {
                    _focused = false;
                    _pending.Clear();
                    _modifiers = 0;
                    _board?.CancelContacts();
                }
                if (e.WindowKind is Expose or Resized or SizeChanged) _board?.Redraw();
            }
            else if (_focused && (e.Type is KeyDown or KeyUp))
            {
                _modifiers = e.Modifiers;
                if (e.Type == KeyUp || MapKeyDown(e.KeyCode, _modifiers) is not { } command) continue;
                if (command.Key == GameKey.F3 && !command.Shift && !command.Alt && !command.Control && ToggleKeyboardSounds is { } toggle)
                { if (e.Repeat == 0) toggle(); }
                else if (_pending.Count < 128) _pending.Enqueue(command);
            }
            else if (_focused && e.Type == TextInput)
            {
                foreach (char c in e.GetText())
                    if (_pending.Count < 128 && MapText(c, _modifiers) is { } text) _pending.Enqueue(text);
            }
        }
        DrawBoard();
    }

    // Printable characters come from the text event, not from keydown:
    // keyboard layout, accents/IME, and Shift therefore don't double type.
    public static DesktopKeyEvent? MapText(char c, ushort modifiers = 0)
    {
        if (char.IsControl(c) || ((modifiers & 0x3c0) != 0 && !IsAltGr(modifiers))) return null;
        var key = c == ' ' ? GameKey.Space : LetterOrDigit(c);
        return new(key, key, c, (modifiers & 0x3) != 0, false, false);
    }

    private static bool IsAltGr(ushort mods) => (mods & 0x4000) != 0 || (mods & 0xc0) != 0 && (mods & 0x200) != 0;

    public static DesktopKeyEvent? MapKeyDown(int code, ushort modifiers)
    {
        bool shift = (modifiers & 0x3) != 0, control = (modifiers & 0xc0) != 0, alt = (modifiers & 0x300) != 0;
        bool altGr = IsAltGr(modifiers);
        GameKey key = code switch
        {
            8 => GameKey.Backspace, 9 => GameKey.Tab, 13 => GameKey.Enter, 27 => GameKey.Escape, 127 => GameKey.Delete,
            ScancodeMask | 74 => GameKey.Home, ScancodeMask | 75 => GameKey.PageUp,
            ScancodeMask | 77 => GameKey.End, ScancodeMask | 78 => GameKey.PageDown,
            ScancodeMask | 79 => GameKey.Right, ScancodeMask | 80 => GameKey.Left,
            ScancodeMask | 81 => GameKey.Down, ScancodeMask | 82 => GameKey.Up, ScancodeMask | 88 => GameKey.Enter,
            >= (ScancodeMask | 58) and <= (ScancodeMask | 69) => (GameKey)((int)GameKey.F1 + code - (ScancodeMask | 58)),
            _ => GameKey.None
        };
        if (key != GameKey.None) return new(key, key, '\0', shift, alt, control);
        if ((!alt && !control) || altGr || code is < 0 or > char.MaxValue) return null;
        char typed = (char)code;
        key = typed == ' ' ? GameKey.Space : LetterOrDigit(typed);
        return key == GameKey.None ? null : new(key, key, key == GameKey.Space ? ' ' : '\0', shift, alt, control);
    }

    private static GameKey LetterOrDigit(char c) => c switch
    {
        >= 'a' and <= 'z' => (GameKey)((int)GameKey.A + c - 'a'),
        >= 'A' and <= 'Z' => (GameKey)((int)GameKey.A + c - 'A'),
        >= '0' and <= '9' => (GameKey)((int)GameKey.D0 + c - '0'),
        _ => GameKey.None
    };

    public void Dispose()
    {
        if (_renderer != 0) { Native.DestroyRenderer(_renderer); _renderer = 0; }
        if (_window != 0) { Native.StopTextInput(); Native.DestroyWindow(_window); _window = 0; }
        if (_video) { Native.QuitSubSystem(Video); _video = false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int X, Y, W, H; }

    // SDL2's event union is 56 bytes on the supported 32/64-bit ABIs.
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct Event
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public uint WindowId;
        [FieldOffset(12)] public byte WindowKind;
        [FieldOffset(13)] public byte Repeat;
        [FieldOffset(20)] public int KeyCode;
        [FieldOffset(24)] public ushort Modifiers;
        [FieldOffset(12)] public uint MouseId;
        [FieldOffset(16)] public byte MouseButton;
        [FieldOffset(20)] public int MouseX;
        [FieldOffset(24)] public int MouseY;
        [FieldOffset(8)] public long TouchId;
        [FieldOffset(16)] public long FingerId;
        [FieldOffset(24)] public float FingerX;
        [FieldOffset(28)] public float FingerY;
        [FieldOffset(44)] public uint FingerWindowId;
        [FieldOffset(12)] public uint T0;
        [FieldOffset(16)] public uint T1;
        [FieldOffset(20)] public uint T2;
        [FieldOffset(24)] public uint T3;
        [FieldOffset(28)] public uint T4;
        [FieldOffset(32)] public uint T5;
        [FieldOffset(36)] public uint T6;
        [FieldOffset(40)] public uint T7;

        public string GetText()
        {
            ReadOnlySpan<uint> words = [T0, T1, T2, T3, T4, T5, T6, T7];
            var bytes = MemoryMarshal.AsBytes(words);
            int end = bytes.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
        }
    }

    private static class Native
    {
        private const string Lib = "miropia-sdl2";
        static Native() => NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, Resolve);
        private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (name != Lib) return 0;
            string[] paths = OperatingSystem.IsWindows() ? [Path.Combine(AppContext.BaseDirectory, "SDL2.dll")] : OperatingSystem.IsMacOS()
                ? ["libSDL2-2.0.dylib", "libSDL2.dylib"] : ["libSDL2-2.0.so.0", "libSDL2-2.0.so"];
            foreach (string path in paths)
                if (NativeLibrary.TryLoad(path, assembly, searchPath, out nint handle)) return handle;
            return 0;
        }
        [DllImport(Lib, EntryPoint = "SDL_InitSubSystem", CallingConvention = CallingConvention.Cdecl)] internal static extern int InitSubSystem(uint flags);
        [DllImport(Lib, EntryPoint = "SDL_QuitSubSystem", CallingConvention = CallingConvention.Cdecl)] internal static extern void QuitSubSystem(uint flags);
        [DllImport(Lib, EntryPoint = "SDL_CreateWindow", CallingConvention = CallingConvention.Cdecl)] internal static extern nint CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int x, int y, int width, int height, uint flags);
        [DllImport(Lib, EntryPoint = "SDL_ShowWindow", CallingConvention = CallingConvention.Cdecl)] internal static extern void ShowWindow(nint window);
        [DllImport(Lib, EntryPoint = "SDL_RaiseWindow", CallingConvention = CallingConvention.Cdecl)] internal static extern void RaiseWindow(nint window);
        [DllImport(Lib, EntryPoint = "SDL_GetKeyboardFocus", CallingConvention = CallingConvention.Cdecl)] internal static extern nint GetKeyboardFocus();
        [DllImport(Lib, EntryPoint = "SDL_DestroyWindow", CallingConvention = CallingConvention.Cdecl)] internal static extern void DestroyWindow(nint window);
        [DllImport(Lib, EntryPoint = "SDL_GetWindowID", CallingConvention = CallingConvention.Cdecl)] internal static extern uint GetWindowId(nint window);
        [DllImport(Lib, EntryPoint = "SDL_StartTextInput", CallingConvention = CallingConvention.Cdecl)] internal static extern void StartTextInput();
        [DllImport(Lib, EntryPoint = "SDL_StopTextInput", CallingConvention = CallingConvention.Cdecl)] internal static extern void StopTextInput();
        [DllImport(Lib, EntryPoint = "SDL_PollEvent", CallingConvention = CallingConvention.Cdecl)] internal static extern int PollEvent(out Event e);
        [DllImport(Lib, EntryPoint = "SDL_SetWindowMinimumSize", CallingConvention = CallingConvention.Cdecl)] internal static extern void SetWindowMinimumSize(nint window, int width, int height);
        [DllImport(Lib, EntryPoint = "SDL_GetWindowSize", CallingConvention = CallingConvention.Cdecl)] internal static extern void GetWindowSize(nint window, out int width, out int height);
        [DllImport(Lib, EntryPoint = "SDL_GetNumTouchDevices", CallingConvention = CallingConvention.Cdecl)] internal static extern int GetNumTouchDevices();
        [DllImport(Lib, EntryPoint = "SDL_CaptureMouse", CallingConvention = CallingConvention.Cdecl)] internal static extern int CaptureMouse(int enabled);
        [DllImport(Lib, EntryPoint = "SDL_CreateRenderer", CallingConvention = CallingConvention.Cdecl)] internal static extern nint CreateRenderer(nint window, int index, uint flags);
        [DllImport(Lib, EntryPoint = "SDL_DestroyRenderer", CallingConvention = CallingConvention.Cdecl)] internal static extern void DestroyRenderer(nint renderer);
        [DllImport(Lib, EntryPoint = "SDL_SetRenderDrawColor", CallingConvention = CallingConvention.Cdecl)] internal static extern int SetRenderDrawColor(nint renderer, byte red, byte green, byte blue, byte alpha);
        [DllImport(Lib, EntryPoint = "SDL_RenderClear", CallingConvention = CallingConvention.Cdecl)] internal static extern int RenderClear(nint renderer);
        [DllImport(Lib, EntryPoint = "SDL_RenderFillRect", CallingConvention = CallingConvention.Cdecl)] internal static extern int RenderFillRect(nint renderer, ref Rect rect);
        [DllImport(Lib, EntryPoint = "SDL_RenderPresent", CallingConvention = CallingConvention.Cdecl)] internal static extern void RenderPresent(nint renderer);
        [DllImport(Lib, EntryPoint = "SDL_GetError", CallingConvention = CallingConvention.Cdecl)] private static extern nint GetError();
        internal static string Error() => Marshal.PtrToStringUTF8(GetError()) ?? "SDL window unavailable";
    }
}

internal sealed class SdlWindowClosedException : Exception { }
