using System.Diagnostics;
using System.Runtime.InteropServices;
using Ghostty.Controls;
using Ghostty.Core;
using Ghostty.Native;
using Microsoft.UI.Xaml;

namespace Ghostty.UI;

/// <summary>Tracks windows and handles app-level and shared actions.</summary>
internal sealed partial class WindowManager : IAppActions
{
    public static WindowManager Instance { get; } = new();
    static readonly List<TerminalWindow> Windows = [];
    static TerminalWindow? _focused;
    static bool _quitting;

    public static IReadOnlyList<TerminalWindow> All => Windows;
    public static TerminalWindow? Focused => _focused ?? Windows.LastOrDefault();

    public static TerminalWindow NewWindow(nint inheritFrom = 0, string? command = null, string? workingDirectory = null)
    {
        var w = new TerminalWindow();
        Windows.Add(w);
        w.NewTab(inheritFrom, command, workingDirectory);
        w.Activate();
        return w;
    }

    /// <summary>A window with no tabs yet, for a tab moved from another
    /// window. The caller adds a tab and activates it.</summary>
    public static TerminalWindow NewEmptyWindow()
    {
        var w = new TerminalWindow();
        Windows.Add(w);
        return w;
    }

    public static void SetFocused(TerminalWindow w) => _focused = w;

    /// <summary>
    /// A request from another process (Core.Instance): a plain second
    /// launch, `+new-window` or `+new-tab`. Arguments are the overrides
    /// upstream accepts for a new window: `-e` (the rest of the line is the
    /// command), `--command=`, `--working-directory=` and `--title=`.
    /// Returns null on success, or why it failed.
    /// </summary>
    public static string? HandleRequest(System.Text.Json.Nodes.JsonObject request)
    {
        var action = (string?)request["action"];
        var args = request["args"]?.AsArray().Select(a => (string?)a ?? "").ToList() ?? [];
        string? command = null, workingDirectory = null, title = null;
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a == "-e")
            {
                // Windows commands are one string, which libghostty splits
                // with the Windows rules; quote so the argv survives.
                command = CommandLine.Join(args.Skip(i + 1));
                break;
            }
            if (a.StartsWith("--command=", StringComparison.Ordinal)) command = a["--command=".Length..];
            else if (a.StartsWith("--working-directory=", StringComparison.Ordinal))
            {
                var wd = a["--working-directory=".Length..].Trim();
                workingDirectory = wd switch
                {
                    "home" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "inherit" => null,
                    _ => wd,
                };
            }
            else if (a.StartsWith("--title=", StringComparison.Ordinal)) title = a["--title=".Length..];
            else GhosttyHost.Log($"ipc: ignoring argument {a}");
        }
        if (command == "") return "-e needs a command";

        GhosttyHost.Log($"ipc: {action} ({args.Count} arguments)");
        TerminalWindow window;
        switch (action)
        {
            case "new_window":
                window = NewWindow(0, command, workingDirectory);
                break;
            case "new_tab":
                window = Focused ?? NewEmptyWindow();
                var inherit = window.FocusedTerminal?.Surface ?? 0;
                window.NewTab(inherit, command, workingDirectory);
                window.Activate();
                break;
            case "toggle_quick_terminal":
                return "the quick terminal isn't available on Windows yet";
            default:
                return $"unknown request: {action}";
        }
        if (title is not null && window.ActiveTab is { } tab)
        {
            tab.TitleOverride = title;
            window.UpdateTitle();
        }
        BringToFront(window);
        return null;
    }

    static bool _errorsShowing;

    /// <summary>
    /// Show the configuration errors window if the loaded config has any
    /// (at startup and after each reload, as on macOS). Reload reloads and
    /// shows it again if errors remain; Ignore dismisses it.
    /// </summary>
    public static async void ShowConfigErrors()
    {
        if (_errorsShowing) return;
        var errors = GhosttyHost.ConfigDiagnostics;
        var root = Focused?.Content?.XamlRoot;
        if (errors.Count == 0 || root is null) return;
        _errorsShowing = true;
        bool reload;
        try { reload = await Dialogs.ConfigErrorsAsync(root, errors); }
        finally { _errorsShowing = false; }
        // Reloading raises Reloaded, which shows the window again if needed.
        if (reload) GhosttyHost.ReloadConfig();
    }

    public static void Closed(TerminalWindow w)
    {
        Windows.Remove(w);
        if (_focused == w) _focused = null;
        if (Windows.Count == 0) ExitApp();
    }

    static void ExitApp()
    {
        // quit-after-last-window-closed = false needs somewhere to live with
        // no windows (the tray icon, #54). Until then the last window always
        // quits, so a windowless process never lingers invisibly.
        if (!GhosttyHost.GetBool("quit-after-last-window-closed", true))
            GhosttyHost.Log("exit: quit-after-last-window-closed = false needs the tray icon (#54); quitting anyway");
        GhosttyHost.Log("exit: shutting down libghostty");
        GhosttyHost.Shutdown();
        // WinUI ends the dispatcher loop itself once the last window has
        // closed (DispatcherShutdownMode.OnLastWindowClose); calling
        // Application.Exit() from inside that window's Closed handler crashed
        // during XAML teardown.
        GhosttyHost.Log("exit: libghostty shut down");
    }

    public static async void Quit()
    {
        if (_quitting) return;
        if (GhosttyHost.App != 0 && G.AppNeedsConfirmQuit(GhosttyHost.App) != 0)
        {
            var root = Focused?.Content?.XamlRoot;
            if (!await Dialogs.ConfirmAsync(root, "Quit Ghostty?",
                    "All terminal sessions will be terminated.", "Quit Ghostty"))
                return;
        }
        _quitting = true;
        foreach (var w in Windows.ToList()) w.CloseWithoutConfirm();
    }

    /// <summary>Quit without asking (the session is ending).</summary>
    public static void QuitWithoutConfirm()
    {
        _quitting = true;
        foreach (var w in Windows.ToList()) w.CloseWithoutConfirm();
    }

    /// <summary>Close every window, with one confirmation like macOS.</summary>
    public static async Task CloseAllAsync()
    {
        if (Windows.Any(w => w.Tabs.Any(t => t.Terminals.Any(x => x.NeedsConfirmQuit))))
        {
            var root = Focused?.Content?.XamlRoot;
            if (!await Dialogs.ConfirmAsync(root, "Close All Windows?",
                    "All terminal sessions will be terminated.", "Close All Windows"))
                return;
        }
        foreach (var w in Windows.ToList()) w.CloseWithoutConfirm();
    }

    public static void BringToFront(TerminalWindow w)
    {
        w.Activate();
        SetForegroundWindow(w.Hwnd);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    // ---- App-target actions ------------------------------------------------------

    public bool HandleAppAction(GhosttyActionValue a)
    {
        switch (a.Tag)
        {
            case ActionTag.NewWindow:
                NewWindow(Focused?.FocusedTerminal?.Surface ?? 0);
                return true;
            case ActionTag.Quit:
                Quit();
                return true;
            case ActionTag.CloseAllWindows:
                _ = CloseAllAsync();
                return true;
            default:
                return HandleCommonAction(Focused, null, a);
        }
    }

    /// <summary>Actions that behave the same for app and surface targets.</summary>
    public static bool HandleCommonAction(TerminalWindow? window, TerminalControl? terminal, GhosttyActionValue a)
    {
        switch (a.Tag)
        {
            case ActionTag.OpenUrl:
                // Always handled: if we returned false, libghostty would fall
                // back to rundll32 url.dll,FileProtocolHandler, which runs
                // executables.
                OpenUrl((OpenUrlKind)a.I0, Utf8.FromPtr(a.P1, (nuint)a.P2), window ?? _focused);
                return true;
            case ActionTag.OpenConfig:
                OpenConfig();
                return true;
            case ActionTag.Quit:
                Quit();
                return true;
            case ActionTag.NewWindow:
                NewWindow(terminal?.Surface ?? 0);
                return true;
            case ActionTag.CloseAllWindows:
                _ = CloseAllAsync();
                return true;
            case ActionTag.ReloadConfig:
                GhosttyHost.ReloadConfig();
                return true;
            case ActionTag.ConfigChange:
                return true;
            case ActionTag.ToggleCommandPalette:
                if (window is not null) CommandPalette.Toggle(window);
                return window is not null;
            case ActionTag.CopyTitleToClipboard:
                if (terminal is not null) ClipboardService.SetText(terminal.Title);
                return terminal is not null;
            case ActionTag.DesktopNotification:
                Notifications.Show(Utf8.FromPtr(a.P0) ?? "", Utf8.FromPtr(a.P1) ?? "");
                return true;
            case ActionTag.GotoWindow:
                return GotoWindow(window, a.I0 == 1);
            case ActionTag.SetWindowTheme:
                // App-wide (set_window_theme targets the app).
                foreach (var w in Windows) w.SetWindowTheme(a.I0);
                return true;

            // Status notifications: libghostty tells us, nothing to do yet.
            // Each is tracked in docs: windows/ACTIONS.md.
            case ActionTag.QuitTimer:
            case ActionTag.SelectionChanged:
                return true;
            default:
                if (_unhandled.Add(a.Tag))
                    GhosttyHost.Log($"unhandled action {a.Tag} (logged once)");
                return false;
        }
    }

    static readonly HashSet<ActionTag> _unhandled = [];

    /// <summary>Actions libghostty asked for that the app didn't handle (for tests).</summary>
    public static IEnumerable<string> Unhandled => _unhandled.Select(t => t.ToString());

    /// <summary>GOTO_WINDOW: activate the next or previous window, in
    /// creation order, wrapping around.</summary>
    static bool GotoWindow(TerminalWindow? from, bool next)
    {
        if (Windows.Count < 2) return false;
        int i = from is null ? -1 : Windows.IndexOf(from);
        int j = ((i < 0 ? 0 : i) + (next ? 1 : -1) + Windows.Count) % Windows.Count;
        BringToFront(Windows[j]);
        return true;
    }

    /// <summary>The most recent link decision (for tests).</summary>
    public static string? LastUrlDecision { get; private set; }

    static async void OpenUrl(OpenUrlKind kind, string? url, TerminalWindow? window)
    {
        if (url is null) return;
        var root = window?.Content?.XamlRoot;

        // TEXT and HTML come from libghostty itself (the config file, or a
        // file it just wrote for write_*_file:open), so open them as is.
        if (kind is OpenUrlKind.Text or OpenUrlKind.Html)
        {
            LastUrlDecision = $"trusted {kind}";
            ShellOpen(url, textFallback: kind == OpenUrlKind.Text);
            return;
        }

        // OSC 8 hyperlinks and detected links come from terminal output,
        // which any program (or file being cat'ed) controls.
        var decision = UntrustedUrl.Classify(url, allowBarePath: kind == OpenUrlKind.Unknown);
        LastUrlDecision = decision.ToString();
        GhosttyHost.Log($"open url ({kind}): {UntrustedUrl.Display(url)} -> {decision.GetType().Name}");
        switch (decision)
        {
            case UrlDecision.Allow allow:
                ShellOpen(allow.Target, textFallback: false);
                break;
            case UrlDecision.Confirm confirm:
                if (await Dialogs.ConfirmAsync(root, "Open Link?",
                        $"This link opens whichever app is registered for \"{confirm.Scheme}:\" links:\n\n"
                        + UntrustedUrl.Display(confirm.Target),
                        "Open", "Cancel") && root is not null)
                    ShellOpen(confirm.Target, textFallback: false);
                break;
            case UrlDecision.Deny deny:
                await Dialogs.InfoAsync(root, "Link Blocked",
                    deny.Reason + "\n\n" + UntrustedUrl.Display(url));
                break;
        }
    }

    static void ShellOpen(string target, bool textFallback)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex) when (textFallback && File.Exists(target))
        {
            // No app is associated with the extension (e.g. .ghostty).
            GhosttyHost.Log($"open {target}: {ex.Message}; using Notepad");
            Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { target } });
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"open url failed: {ex.Message}");
        }
    }

    public static void OpenConfig()
    {
        var s = G.ConfigOpenPath();
        string? path = s.Ptr == 0 ? null : Utf8.FromPtr(s.Ptr, s.Len);
        G.StringFree(s);
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "# Ghostty configuration. See https://ghostty.org/docs/config\n");
            }
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "edit" });
            }
            catch
            {
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"open config failed: {ex.Message}");
        }
    }
}
