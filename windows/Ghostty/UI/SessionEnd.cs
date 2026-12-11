using System.Runtime.InteropServices;
using Ghostty.Core;
using Ghostty.Native;

namespace Ghostty.UI;

/// <summary>
/// Windows shutdown, restart and logoff (#34). The Mac asks "Quit Ghostty?"
/// from applicationShouldTerminate; on Windows an app can't show its own
/// dialog at that point, so while a process is running Ghostty blocks the
/// session end with a reason. Windows then lists Ghostty on its "apps are
/// preventing shutdown" screen with that reason, where the user picks
/// "Shut down anyway" or "Cancel". At an idle prompt nothing is blocked.
/// </summary>
internal static unsafe partial class SessionEnd
{
    const uint WM_QUERYENDSESSION = 0x0011;
    const uint WM_ENDSESSION = 0x0016;
    const uint WM_NCDESTROY = 0x0082;
    const nuint SubclassId = 0x6768_7374; // "ghst"

    public const string Reason = "Terminal sessions are still running. If you continue, their processes will be killed.";

    static readonly Dictionary<nint, TerminalWindow> Windows = [];

    // Block reasons belong to windows: each top-level window gets its own
    // WM_QUERYENDSESSION, sets its own reason and must clear its own.
    static readonly HashSet<nint> BlockedWindows = [];

    /// <summary>Is any window refusing the session end (a reason set and
    /// not yet cleared)?</summary>
    public static bool Blocked => BlockedWindows.Count > 0;

    public static void Attach(TerminalWindow window)
    {
        Windows[window.Hwnd] = window;
        SetWindowSubclass(window.Hwnd, &Proc, SubclassId, 0);
    }

    [UnmanagedCallersOnly]
    static nint Proc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            switch (msg)
            {
                case WM_QUERYENDSESSION:
                    return QueryEnd(hwnd) ? 1 : 0;
                case WM_ENDSESSION:
                    Ended(hwnd, wParam != 0);
                    return 0;
                case WM_NCDESTROY:
                    Clear(hwnd);
                    Windows.Remove(hwnd);
                    RemoveWindowSubclass(hwnd, &Proc, SubclassId);
                    break;
            }
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"session end: {ex.Message}");
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>May the session end? Refuses (with a reason) while any
    /// terminal has a running process.</summary>
    static bool QueryEnd(nint hwnd)
    {
        bool busy = GhosttyHost.App != 0 && G.AppNeedsConfirmQuit(GhosttyHost.App) != 0;
        if (!busy)
        {
            Clear(hwnd);
            return true;
        }
        fixed (char* r = Reason) ShutdownBlockReasonCreate(hwnd, r);
        BlockedWindows.Add(hwnd);
        GhosttyHost.Log("session end: blocked, processes still running");
        return false;
    }

    static void Ended(nint hwnd, bool ending)
    {
        Clear(hwnd);
        if (!ending) return;
        // The user chose to end the session anyway: close everything now,
        // without asking, before Windows terminates the process.
        GhosttyHost.Log("session end: closing all windows");
        WindowManager.QuitWithoutConfirm();
    }

    static void Clear(nint hwnd)
    {
        if (!BlockedWindows.Remove(hwnd)) return;
        ShutdownBlockReasonDestroy(hwnd);
    }

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hwnd, delegate* unmanaged<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint hwnd, delegate* unmanaged<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShutdownBlockReasonCreate(nint hwnd, char* reason);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShutdownBlockReasonDestroy(nint hwnd);
}
