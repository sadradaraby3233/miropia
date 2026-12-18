using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenWorld.Client;

// A native accessible error when the graphical installer build cannot
// initialize SDL, rather than writing to stderr where players can't see it.
[SupportedOSPlatform("windows")]
internal static class WindowsStartupError
{
    internal static void Show(string title, string message) => MessageBoxW(0, message, title, 0x10);
    internal static bool HasConsole => GetConsoleWindow() != 0;
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetConsoleWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string title, uint flags);
}
