using System.Reflection;
using System.Runtime.InteropServices;
using OpenWorld.Engine.Audio;

namespace OpenWorld.Backends;

/// <summary>Two-channel fallback for loose Ogg Vorbis and PCM/float WAV assets.
/// WorldAudio supplies gain, pan, and occlusion; SDL only opens the device.</summary>
public sealed class StereoBackend : IAudioBackend, IDisposable
{
    private readonly StereoSampleBank _bank;
    private readonly Sdl.AudioCallback _render;
    private uint _device;
    private bool _initialised;
    public bool Available => _device != 0;
    public string UnavailableReason { get; private set; } = "";
    public bool HrtfEnabled { get => false; set { } }

    public StereoBackend(string root)
    {
        _bank = new StereoSampleBank(root);
        _render = Render;
        try
        {
            if (Sdl.Init(Sdl.Audio) != 0) { UnavailableReason = Sdl.Error(); return; }
            _initialised = true;
            var spec = new Sdl.AudioSpec
            {
                Frequency = StereoMixer.OutputRate, Format = BitConverter.IsLittleEndian ? (ushort)0x8120 : (ushort)0x9120,
                Channels = 2, Samples = 512, Callback = Marshal.GetFunctionPointerForDelegate(_render)
            };
            _device = Sdl.Open(IntPtr.Zero, 0, ref spec, IntPtr.Zero, 0);
            if (_device == 0) { UnavailableReason = Sdl.Error(); Dispose(); return; }
            Sdl.Pause(_device, 0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException)
        {
            UnavailableReason = ex.GetBaseException().Message;
            Dispose();
        }
    }

    public IAudioVoice? Play(string entry, MixerCategory category, bool loop) =>
        Available ? _bank.Play(entry, category, loop) : null;

    internal static StereoClip? Decode(string path) => StereoSampleBank.Decode(path);

    private unsafe void Render(IntPtr _, IntPtr buffer, int bytes) => _bank.Render(new Span<float>((void*)buffer, bytes / sizeof(float)));

    public void Dispose()
    {
        if (_device != 0) { Sdl.Close(_device); _device = 0; }
        if (_initialised) { Sdl.Quit(Sdl.Audio); _initialised = false; }
        _bank.Clear();
        GC.KeepAlive(_render);
    }

    private static class Sdl
    {
        private const string Library = "openworld-sdl2";
        internal const uint Audio = 0x10;
        static Sdl() => NativeLibrary.SetDllImportResolver(typeof(Sdl).Assembly, Resolve);
        private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (name != Library) return IntPtr.Zero;
            string[] names = OperatingSystem.IsWindows() ? [Path.Combine(AppContext.BaseDirectory, "SDL2.dll")] : OperatingSystem.IsMacOS() ? ["libSDL2-2.0.dylib"] : ["libSDL2-2.0.so", "libSDL2-2.0.so.0"];
            foreach (string candidate in names)
                if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle)) return handle;
            return IntPtr.Zero;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void AudioCallback(IntPtr user, IntPtr stream, int bytes);
        [StructLayout(LayoutKind.Sequential)]
        internal struct AudioSpec
        {
            internal int Frequency;
            internal ushort Format;
            internal byte Channels, Silence;
            internal ushort Samples, Padding;
            internal uint Size;
            internal IntPtr Callback, User;
        }
        [DllImport(Library, EntryPoint = "SDL_InitSubSystem", CallingConvention = CallingConvention.Cdecl)] internal static extern int Init(uint flags);
        [DllImport(Library, EntryPoint = "SDL_QuitSubSystem", CallingConvention = CallingConvention.Cdecl)] internal static extern void Quit(uint flags);
        [DllImport(Library, EntryPoint = "SDL_OpenAudioDevice", CallingConvention = CallingConvention.Cdecl)] internal static extern uint Open(IntPtr device, int capture, ref AudioSpec desired, IntPtr obtained, int changes);
        [DllImport(Library, EntryPoint = "SDL_PauseAudioDevice", CallingConvention = CallingConvention.Cdecl)] internal static extern void Pause(uint device, int pause);
        [DllImport(Library, EntryPoint = "SDL_CloseAudioDevice", CallingConvention = CallingConvention.Cdecl)] internal static extern void Close(uint device);
        [DllImport(Library, EntryPoint = "SDL_GetError", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr GetError();
        internal static string Error() => Marshal.PtrToStringUTF8(GetError()) ?? "SDL audio unavailable";
    }
}
