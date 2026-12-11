using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Ghostty.UI;

namespace Ghostty.Core;

/// <summary>
/// A line-based control pipe for automated testing, enabled only when
/// GHOSTTY_TEST_PIPE=1. Pipe: \\.\pipe\ghostty-test-&lt;pid&gt;, current user only.
/// Every command runs on the UI thread (libghostty must only be called
/// there). Commands:
///   state                  windows, tabs, splits, focus, titles
///   action &lt;binding&gt;       run a binding action on the focused terminal
///   text &lt;string&gt;         type text (\n = Enter, \t = Tab, \e = Esc)
///   read                   visible text of the focused terminal
///   activate               bring the focused window to the foreground
///   close-window           close the focused window (with confirmations)
///   quit                   quit (with confirmation if needed)
///   snapshot &lt;path.bmp&gt;    render the window's XAML to a BMP
/// Each reply is one JSON line: {"ok":true,...} or {"ok":false,"error":...}.
/// </summary>
internal static class TestPipe
{
    static Microsoft.UI.Dispatching.DispatcherQueue? _ui;

    /// <summary>Call on the UI thread.</summary>
    public static void StartIfEnabled()
    {
        if (Environment.GetEnvironmentVariable("GHOSTTY_TEST_PIPE") != "1") return;
        _ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var thread = new Thread(Serve) { IsBackground = true, Name = "Ghostty test pipe" };
        thread.Start();
        GhosttyHost.Log($"test pipe: \\\\.\\pipe\\ghostty-test-{Environment.ProcessId}");
    }

    static void Serve()
    {
        var name = $"ghostty-test-{Environment.ProcessId}";
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe, new UTF8Encoding(false));
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    writer.WriteLine(RunOnUi(line.Trim()));
                }
            }
            catch (IOException)
            {
                // Client disconnected; wait for the next one.
            }
            catch (Exception ex)
            {
                GhosttyHost.Log($"test pipe: {ex.Message}");
                Thread.Sleep(200);
            }
        }
    }

    static string RunOnUi(string line)
    {
        if (line.StartsWith("snapshot ", StringComparison.Ordinal))
            return RunOnUiAsync(() => Snapshot(line["snapshot ".Length..]));

        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_ui is null || !_ui.TryEnqueue(() =>
            {
                try { tcs.SetResult(Execute(line)); }
                catch (Exception ex) { tcs.SetResult(Error(ex.Message)); }
            }))
            return Error("dispatcher unavailable");
        return tcs.Task.Wait(TimeSpan.FromSeconds(10)) ? tcs.Task.Result : Error("timeout");
    }

    static string RunOnUiAsync(Func<Task<string>> work)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_ui is null || !_ui.TryEnqueue(async () =>
            {
                try { tcs.SetResult(await work()); }
                catch (Exception ex) { tcs.SetResult(Error(ex.Message)); }
            }))
            return Error("dispatcher unavailable");
        return tcs.Task.Wait(TimeSpan.FromSeconds(10)) ? tcs.Task.Result : Error("timeout");
    }

    /// <summary>snapshot &lt;path.bmp&gt;: render the focused window's XAML
    /// content (not the swapchain contents) to a BMP. Works while the
    /// session is locked, unlike screen capture.</summary>
    static async Task<string> Snapshot(string path)
    {
        var window = WindowManager.Focused ?? WindowManager.All.FirstOrDefault();
        if (window?.Content is not Microsoft.UI.Xaml.UIElement root) return Error("no window");
        var rtb = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await rtb.RenderAsync(root);
        var buffer = await rtb.GetPixelsAsync();
        var pixels = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(buffer);
        int w = rtb.PixelWidth, h = rtb.PixelHeight;
        using (var f = File.Create(path))
        using (var bw = new BinaryWriter(f))
        {
            bw.Write((byte)'B'); bw.Write((byte)'M');
            bw.Write(54 + pixels.Length); bw.Write(0); bw.Write(54);
            bw.Write(40); bw.Write(w); bw.Write(-h); bw.Write((short)1); bw.Write((short)32);
            bw.Write(0); bw.Write(pixels.Length); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
            bw.Write(pixels);
        }
        return Ok(new { width = w, height = h });
    }

    static string Execute(string line)
    {
        // "w=N <command>" runs a command against window N (in creation
        // order) instead of the focused window.
        TerminalWindow? pinned = null;
        if (line.StartsWith("w=") && line.IndexOf(' ') is > 2 and var wsp &&
            int.TryParse(line[2..wsp], out var wi))
        {
            if (wi < 0 || wi >= WindowManager.All.Count) return Error($"no window {wi}");
            pinned = WindowManager.All[wi];
            line = line[(wsp + 1)..];
        }
        int sp = line.IndexOf(' ');
        var cmd = sp < 0 ? line : line[..sp];
        var arg = sp < 0 ? "" : line[(sp + 1)..];
        var window = pinned ?? WindowManager.Focused;
        var terminal = window?.FocusedTerminal;

        switch (cmd)
        {
            case "state":
                return Ok(new { windows = WindowManager.All.Select(Describe).ToArray() });
            case "action":
                if (terminal is null) return Error("no terminal");
                return Ok(new { performed = terminal.PerformBindingAction(arg) });
            case "text":
                if (terminal is null) return Error("no terminal");
                terminal.SendText(Unescape(arg));
                return Ok(new { });
            case "renderer-health":
                // renderer-health <healthy|unhealthy>: drive the RENDERER_HEALTH
                // handler (a real failure can't be produced on demand).
                if (terminal is null) return Error("no terminal");
                terminal.SetRendererHealthy(arg != "unhealthy");
                return Ok(new { healthy = terminal.RendererHealthy });
            case "palette":
            {
                // palette | palette query <text> | palette enter
                if (window is null) return Error("no window");
                if (arg.StartsWith("query ", StringComparison.Ordinal))
                    return UI.CommandPalette.SetQuery(window, arg[6..]) ? Ok(new { }) : Error("palette not open");
                if (arg == "enter")
                    return UI.CommandPalette.Submit(window) ? Ok(new { }) : Error("palette not open or empty");
                return Ok(new { palette = UI.CommandPalette.Describe(window) });
            }
            case "instance":
            {
                var (name, sddl) = Instance.Describe();
                return Ok(new { name, sddl });
            }
            case "session":
                return Ok(new { blocked = UI.SessionEnd.Blocked });
            case "regions":
                if (window is null) return Error("no window");
                return Ok(window.TitleBarRegions());
            case "read":
                if (terminal is null) return Error("no terminal");
                return Ok(new { text = terminal.ReadViewport() });
            case "activate":
                if (window is null) return Error("no window");
                WindowManager.BringToFront(window);
                return Ok(new { hwnd = window.Hwnd.ToInt64() });
            case "close-window":
                if (window is null) return Error("no window");
                window.RequestClose();
                return Ok(new { });
            case "dialog":
                // dialog          -> title of the open dialog (or null)
                // dialog accept   -> press the primary button
                // dialog cancel   -> press the close button
                if (arg == "") return Ok(new { title = Dialogs.CurrentTitle });
                return Ok(new { answered = Dialogs.Answer(arg == "accept") });
            case "frame":
                // frame <path.bmp>: save the focused terminal's next frame.
                if (terminal is null) return Error("no terminal");
                terminal.DumpNextFrame(arg);
                return Ok(new { });
            case "crash-native":
                // Fault inside ghostty-internal.dll (null app handle) to
                // exercise the SEH crash reporter.
                Native.G.AppSetFocus(0, true);
                return Ok(new { });
            case "quit":
                WindowManager.Quit();
                return Ok(new { });
            case "click":
            {
                // click <x> <y> [ctrl|shift|alt...]: left click at a point in
                // the focused terminal (DIPs from its top-left).
                if (terminal is null) return Error("no terminal");
                var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) return Error("usage: click <x> <y> [mods]");
                var mods = Native.Mods.None;
                foreach (var m in parts.Skip(2))
                    mods |= m switch
                    {
                        "ctrl" => Native.Mods.Ctrl,
                        "shift" => Native.Mods.Shift,
                        "alt" => Native.Mods.Alt,
                        _ => Native.Mods.None,
                    };
                var at = Point(parts[0], parts[1]);
                terminal.SendMouseButton(at, Native.MouseButton.Left, true, mods);
                terminal.SendMouseButton(at, Native.MouseButton.Left, false, mods);
                return Ok(new { });
            }
            case "hover":
            {
                // hover <x> <y>: move the pointer (DIPs); returns the banner text.
                if (terminal is null) return Error("no terminal");
                var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var hoverMods = parts.Skip(2).Contains("ctrl") ? Native.Mods.Ctrl : Native.Mods.None;
                terminal.SendMousePos(Point(parts[0], parts[1]), hoverMods);
                return Ok(new { banner = terminal.LinkBannerText });
            }
            case "banner":
                if (terminal is null) return Error("no terminal");
                return Ok(new { banner = terminal.LinkBannerText });
            case "key":
            {
                // key <vk> [ctrl] [shift] [alt] [altgr] [super] [down|up]
                // <vk> is a Windows.System.VirtualKey name (A, Number1, Enter,
                // F5, Left...) or a number (0x41). The text is what the current
                // layout produces for that key and modifiers.
                if (terminal is null) return Error("no terminal");
                var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return Error("usage: key <vk> [mods] [down|up]");
                Windows.System.VirtualKey vk;
                if (parts[0].StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    vk = (Windows.System.VirtualKey)Convert.ToInt32(parts[0], 16);
                else if (!Enum.TryParse(parts[0], true, out vk))
                    return Error($"unknown key {parts[0]}");
                var mods = Native.Mods.None;
                bool down = true, up = true;
                foreach (var m in parts.Skip(1))
                {
                    switch (m)
                    {
                        case "ctrl": mods |= Native.Mods.Ctrl; break;
                        case "shift": mods |= Native.Mods.Shift; break;
                        case "alt": mods |= Native.Mods.Alt; break;
                        case "altgr": mods |= Native.Mods.Ctrl | Native.Mods.Alt | Native.Mods.AltRight; break;
                        case "super": mods |= Native.Mods.Super; break;
                        case "down": up = false; break;
                        case "up": down = false; break;
                        default: return Error($"unknown modifier {m}");
                    }
                }
                var (text, dead) = down ? Input.KeyInput.TextFor(vk, mods) : (null, false);
                // A dead key sends nothing, as in HandleKey; the next key composes.
                if (dead) return Ok(new { text, dead });
                var (scan, ext) = Input.KeyInput.ScanFor(vk);
                if (down) terminal.SendKey(Native.InputAction.Press, vk, scan, ext, mods, text);
                if (up) terminal.SendKey(Native.InputAction.Release, vk, scan, ext, mods, null);
                return Ok(new { text, dead, scan, ext });
            }
            case "layout":
            {
                // layout <KLID>|reset: translate injected keys with another
                // keyboard layout (00000407 German, 0000040C French AZERTY).
                try
                {
                    var r = Input.KeyInput.SetLayoutOverride(arg is "" or "reset" ? null : arg);
                    return Ok(new { layout = r });
                }
                catch (ArgumentException ex) { return Error(ex.Message); }
            }
            case "mouse":
            {
                // mouse <press|release|move> <x> <y> [left|right|middle] [ctrl shift alt] [pane=N]
                // through the control's pointer path (DIPs). A right press
                // that libghostty leaves unconsumed opens the context menu.
                // pane=N targets the active tab's Nth pane (default: focused).
                var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                if (parts.FirstOrDefault(p => p.StartsWith("pane=")) is { } paneArg)
                {
                    parts.Remove(paneArg);
                    var panes = window?.ActiveTab?.Terminals.ToList() ?? [];
                    int n = int.Parse(paneArg[5..]);
                    if (n < 0 || n >= panes.Count) return Error($"no pane {n}");
                    terminal = panes[n];
                }
                if (terminal is null) return Error("no terminal");
                if (parts.Count < 3) return Error("usage: mouse <press|release|move> <x> <y> [button] [mods] [pane=N]");
                var at = Point(parts[1], parts[2]);
                var button = Native.MouseButton.Left;
                var mods = Native.Mods.None;
                foreach (var m in parts.Skip(3))
                {
                    switch (m)
                    {
                        case "left": button = Native.MouseButton.Left; break;
                        case "right": button = Native.MouseButton.Right; break;
                        case "middle": button = Native.MouseButton.Middle; break;
                        case "ctrl": mods |= Native.Mods.Ctrl; break;
                        case "shift": mods |= Native.Mods.Shift; break;
                        case "alt": mods |= Native.Mods.Alt; break;
                        default: return Error($"unknown option {m}");
                    }
                }
                switch (parts[0])
                {
                    case "move":
                        terminal.SendMousePos(at, mods);
                        return Ok(new { });
                    case "press":
                    case "release":
                    {
                        bool consumed = terminal.SendMouseButton(at, button, parts[0] == "press", mods);
                        bool menu = false;
                        if (parts[0] == "press" && button == Native.MouseButton.Right && !consumed)
                        {
                            terminal.ShowContextMenu(at);
                            menu = true;
                        }
                        return Ok(new { consumed, menu, items = menu ? terminal.LastContextMenu : null });
                    }
                    default: return Error($"unknown mouse action {parts[0]}");
                }
            }
            case "unhandled":
                return Ok(new { unhandled = UI.WindowManager.Unhandled.ToArray() });
            case "windowmenu":
                return Ok(new { items = UI.WindowMenu.Describe() });
            case "menuclose":
                terminal?.HideContextMenu();
                return Ok(new { });
            case "menuinvoke":
                // menuinvoke <title>: run a context menu item as a click would.
                if (terminal is null) return Error("no terminal");
                return terminal.InvokeContextMenuItem(arg) ? Ok(new { }) : Error($"no enabled item {arg}");
            case "scroll":
            {
                // scroll <wheelDelta> [h]: 120 per notch; other values are
                // precision (touchpad) deltas.
                if (terminal is null) return Error("no terminal");
                var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 1 || !int.TryParse(parts[0], out int wd)) return Error("usage: scroll <delta> [h]");
                terminal.SendScroll(wd, parts.Skip(1).Contains("h"));
                return Ok(new { });
            }
            case "selection":
            {
                if (terminal is null) return Error("no terminal");
                return Ok(new { text = terminal.SelectionText() });
            }
            case "framestats":
            {
                // framestats [reset]: presented frames and interval percentiles
                // for the focused terminal.
                if (terminal is null) return Error("no terminal");
                var st = terminal.Stats;
                if (arg == "reset") { st.Reset(); return Ok(new { }); }
                return Ok(new
                {
                    frames = st.Frames,
                    intervals = st.Intervals,
                    p50 = st.Percentile(50),
                    p95 = st.Percentile(95),
                    p99 = st.Percentile(99),
                    max = st.Percentile(100),
                });
            }
            case "urlcheck":
            {
                // urlcheck <osc8|unknown> <url>: the link policy's decision.
                int sp2 = arg.IndexOf(' ');
                if (sp2 < 0) return Error("usage: urlcheck <osc8|unknown> <url>");
                var decision = UntrustedUrl.Classify(arg[(sp2 + 1)..], allowBarePath: arg[..sp2] == "unknown");
                return Ok(new { decision = decision.ToString() });
            }
            case "clipboard":
            {
                // clipboard: the selection buffer and the system clipboard text.
                string? system = null;
                try
                {
                    var view = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                    if (view.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                        system = view.GetTextAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (Exception ex) { system = "error: " + ex.Message; }
                return Ok(new { selection = ClipboardService.Selection, system });
            }
            case "lasturl":
                return Ok(new { decision = WindowManager.LastUrlDecision });
            default:
                return Error($"unknown command: {cmd}");
        }
    }

    static object Describe(TerminalWindow w) => new
    {
        hwnd = w.Hwnd.ToInt64(),
        title = w.Title,
        focused = WindowManager.Focused == w,
        presenter = w.AppWindow.Presenter.Kind.ToString(),
        maximized = w.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Maximized },
        floating = w.IsFloating,
        decorated = w.HasDecorations,
        theme = w.ThemeName,
        backdrop = w.Backdrop,
        highContrast = w.HighContrast,
        size = new { w.AppWindow.Size.Width, w.AppWindow.Size.Height },
        clientSize = new { w.AppWindow.ClientSize.Width, w.AppWindow.ClientSize.Height },
        minSize = w.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op
            ? new { Width = op.PreferredMinimumWidth, Height = op.PreferredMinimumHeight }
            : null,
        activeTab = w.ActiveTab is null ? -1 : w.Tabs.ToList().IndexOf(w.ActiveTab),
        tabs = w.Tabs.Select(t => new
        {
            title = t.Item.Header?.ToString(),
            zoomed = t.Zoomed,
            panes = t.Terminals.Select(x => new
            {
                title = x.Title,
                pwd = x.Pwd,
                focused = t.Focused == x,
                surface = x.Surface != 0,
                frames = x.Stats.Frames,
                needsConfirm = x.NeedsConfirmQuit,
                exitMessage = x.ExitMessage,
                exitError = x.ExitError,
                rendererHealthy = x.RendererHealthy,
                commandsFinished = x.CommandsFinished,
                lastExitCode = x.LastExitCode,
                mouseShape = x.MouseShape.ToString(),
                cursorHidden = Controls.Cursors.Hidden,
                grid = x.Grid(),
                width = Math.Round(x.ActualWidth),
                height = Math.Round(x.ActualHeight),
            }).ToArray(),
        }).ToArray(),
    };

    static Windows.Foundation.Point Point(string x, string y) => new(
        double.Parse(x, System.Globalization.CultureInfo.InvariantCulture),
        double.Parse(y, System.Globalization.CultureInfo.InvariantCulture));

    static string Unescape(string s) => s
        .Replace("\\n", "\r")
        .Replace("\\t", "\t")
        .Replace("\\e", "\x1b")
        .Replace("\\\\", "\\");

    // The test pipe (GHOSTTY_TEST_PIPE=1, development only) serialises
    // anonymous types by reflection. It would need a JsonSerializerContext
    // before it could run in a trimmed or Native AOT build.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Development-only test pipe")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Development-only test pipe")]
    static string Ok(object payload)
    {
        var json = JsonSerializer.SerializeToNode(payload)!.AsObject();
        json["ok"] = true;
        return json.ToJsonString();
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Development-only test pipe")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Development-only test pipe")]
    static string Error(string message) => JsonSerializer.Serialize(new { ok = false, error = message });
}
