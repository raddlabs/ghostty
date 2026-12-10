using System.Runtime.InteropServices;
using Ghostty.Controls;
using Ghostty.Core;

namespace Ghostty.UI;

/// <summary>
/// The terminal bell, following bell-features:
/// <list type="bullet">
/// <item><c>attention</c> (default): an unfocused window flashes its
/// taskbar button until activated.</item>
/// <item><c>title</c> (default): the surface's title gets a 🔔 prefix until
/// it is focused or receives a key (as the macOS app).</item>
/// </list>
/// <c>system</c>, <c>audio</c> and <c>border</c> come with #51.
/// </summary>
internal static partial class Bell
{
    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public nint hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FLASHWINFO info);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    const uint FLASHW_TRAY = 0x2;
    const uint FLASHW_TIMERNOFG = 0xC;

    // BellFeatures bit order (Config.zig): system, audio, attention, title, border.
    const uint Attention = 1 << 2;
    const uint TitleFeature = 1 << 3;

    public static void Ring(TerminalWindow window, TerminalControl terminal)
    {
        uint features = GhosttyHost.GetUInt("bell-features", Attention | TitleFeature);
        if ((features & TitleFeature) != 0) terminal.SetBell(true);
        if ((features & Attention) == 0) return;
        if (GetForegroundWindow() == window.Hwnd) return;
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = window.Hwnd,
            dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
            uCount = 0,
            dwTimeout = 0,
        };
        FlashWindowEx(ref info);
    }
}
