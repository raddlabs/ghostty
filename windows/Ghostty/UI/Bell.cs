using System.Runtime.InteropServices;
using Ghostty.Controls;

namespace Ghostty.UI;

/// <summary>
/// The terminal bell. Like the macOS app's default "attention" feature, an
/// unfocused window asks for attention (taskbar flash) until activated.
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

    public static void Ring(TerminalWindow window, TerminalControl terminal)
    {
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
