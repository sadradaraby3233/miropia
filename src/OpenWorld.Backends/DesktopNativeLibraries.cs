using System.Reflection;
using System.Runtime.InteropServices;

namespace OpenWorld.Backends;

// .NET permits one resolver per assembly. Both audio devices share it.
internal static class DesktopNativeLibraries
{
    internal const string Sdl = "openworld-sdl2", OpenAl = "openworld-openal";
    static DesktopNativeLibraries() => NativeLibrary.SetDllImportResolver(typeof(DesktopNativeLibraries).Assembly, Resolve);
    internal static void Initialize() { }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        string[] paths = name switch
        {
            Sdl when OperatingSystem.IsWindows() => [Path.Combine(AppContext.BaseDirectory, "SDL2.dll")],
            Sdl when OperatingSystem.IsMacOS() => ["libSDL2-2.0.dylib"],
            Sdl => ["libSDL2-2.0.so.0", "libSDL2-2.0.so"],
            OpenAl when OperatingSystem.IsWindows() => [Path.Combine(AppContext.BaseDirectory, "OpenAL32.dll")],
            OpenAl when OperatingSystem.IsMacOS() => ["libopenal.1.dylib", "/System/Library/Frameworks/OpenAL.framework/OpenAL"],
            OpenAl => ["libopenal.so.1", "libopenal.so"],
            _ => []
        };
        foreach (string path in paths)
            if (NativeLibrary.TryLoad(path, assembly, searchPath, out nint handle)) return handle;
        return 0;
    }
}
