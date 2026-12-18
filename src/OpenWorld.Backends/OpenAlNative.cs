using System.Runtime.InteropServices;

namespace OpenWorld.Backends;

internal static class OpenAlNative
{
    private const string Lib = DesktopNativeLibraries.OpenAl;
    private const CallingConvention Call = CallingConvention.Cdecl;
    internal const int Pitch = 0x1003, Position = 0x1004, Looping = 0x1007, Buffer = 0x1009, Gain = 0x100a,
        Orientation = 0x100f, SourceState = 0x1010, Playing = 0x1012, RolloffFactor = 0x1021, SecOffset = 0x1024,
        SourceRelative = 0x0202, Mono16 = 0x1101, Stereo16 = 0x1103, Hrtf = 0x1992, DirectFilter = 0x20005,
        FilterType = 0x8001, LowPass = 1, LowPassGain = 1, LowPassGainHf = 2;
    static OpenAlNative() => DesktopNativeLibraries.Initialize();

    [DllImport(Lib, EntryPoint = "alcOpenDevice", CallingConvention = Call)] internal static extern nint OpenDevice(nint name);
    [DllImport(Lib, EntryPoint = "alcCloseDevice", CallingConvention = Call)] internal static extern byte CloseDevice(nint device);
    [DllImport(Lib, EntryPoint = "alcCreateContext", CallingConvention = Call)] internal static extern nint CreateContext(nint device, nint attributes);
    [DllImport(Lib, EntryPoint = "alcDestroyContext", CallingConvention = Call)] internal static extern void DestroyContext(nint context);
    [DllImport(Lib, EntryPoint = "alcMakeContextCurrent", CallingConvention = Call)] internal static extern byte MakeCurrent(nint context);
    [DllImport(Lib, EntryPoint = "alcIsExtensionPresent", CallingConvention = Call)] internal static extern byte DeviceHas(nint device, [MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(Lib, EntryPoint = "alcGetProcAddress", CallingConvention = Call)] internal static extern nint DeviceAddress(nint device, [MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(Lib, EntryPoint = "alcGetIntegerv", CallingConvention = Call)] internal static extern void GetDeviceInt(nint device, int param, int count, out int value);
    [DllImport(Lib, EntryPoint = "alGetProcAddress", CallingConvention = Call)] internal static extern nint Address([MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(Lib, EntryPoint = "alGetError", CallingConvention = Call)] internal static extern int Error();
    [DllImport(Lib, EntryPoint = "alDistanceModel", CallingConvention = Call)] internal static extern void DistanceModel(int model);
    [DllImport(Lib, EntryPoint = "alGenBuffers", CallingConvention = Call)] internal static extern void NewBuffers(int count, out uint buffer);
    [DllImport(Lib, EntryPoint = "alDeleteBuffers", CallingConvention = Call)] internal static extern void DeleteBuffers(int count, in uint buffer);
    [DllImport(Lib, EntryPoint = "alBufferData", CallingConvention = Call)] internal static extern void BufferData(uint buffer, int format, short[] data, int size, int sampleRate);
    [DllImport(Lib, EntryPoint = "alGenSources", CallingConvention = Call)] internal static extern void NewSources(int count, out uint source);
    [DllImport(Lib, EntryPoint = "alDeleteSources", CallingConvention = Call)] internal static extern void DeleteSources(int count, in uint source);
    [DllImport(Lib, EntryPoint = "alSourcei", CallingConvention = Call)] internal static extern void SourceInt(uint source, int param, int value);
    [DllImport(Lib, EntryPoint = "alSourcef", CallingConvention = Call)] internal static extern void SourceFloat(uint source, int param, float value);
    [DllImport(Lib, EntryPoint = "alSource3f", CallingConvention = Call)] internal static extern void SourceVector(uint source, int param, float x, float y, float z);
    [DllImport(Lib, EntryPoint = "alSourcePlay", CallingConvention = Call)] internal static extern void Play(uint source);
    [DllImport(Lib, EntryPoint = "alSourceStop", CallingConvention = Call)] internal static extern void Stop(uint source);
    [DllImport(Lib, EntryPoint = "alGetSourcei", CallingConvention = Call)] internal static extern void GetSourceInt(uint source, int param, out int value);
    [DllImport(Lib, EntryPoint = "alGetSourcef", CallingConvention = Call)] internal static extern void GetSourceFloat(uint source, int param, out float value);
    [DllImport(Lib, EntryPoint = "alListener3f", CallingConvention = Call)] internal static extern void SetListenerVector(int param, float x, float y, float z);
    [DllImport(Lib, EntryPoint = "alListenerfv", CallingConvention = Call)] internal static extern void SetListenerFloats(int param, float[] values);

    [UnmanagedFunctionPointer(Call)] internal delegate byte ResetDevice(nint device, int[] attributes);
    [UnmanagedFunctionPointer(Call)] internal delegate void GenFilters(int count, out uint filter);
    [UnmanagedFunctionPointer(Call)] internal delegate void DeleteFilters(int count, in uint filter);
    [UnmanagedFunctionPointer(Call)] internal delegate void FilterInt(uint filter, int param, int value);
    [UnmanagedFunctionPointer(Call)] internal delegate void FilterFloat(uint filter, int param, float value);
    internal static T? Delegate<T>(nint ptr) where T : Delegate => ptr == 0 ? null : Marshal.GetDelegateForFunctionPointer<T>(ptr);
}
