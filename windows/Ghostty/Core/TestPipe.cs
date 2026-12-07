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
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_ui is null || !_ui.TryEnqueue(() =>
            {
                try { tcs.SetResult(Execute(line)); }
                catch (Exception ex) { tcs.SetResult(Error(ex.Message)); }
            }))
            return Error("dispatcher unavailable");
        return tcs.Task.Wait(TimeSpan.FromSeconds(10)) ? tcs.Task.Result : Error("timeout");
    }

    static string Execute(string line)
    {
        int sp = line.IndexOf(' ');
        var cmd = sp < 0 ? line : line[..sp];
        var arg = sp < 0 ? "" : line[(sp + 1)..];
        var window = WindowManager.Focused;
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
            default:
                return Error($"unknown command: {cmd}");
        }
    }

    static object Describe(TerminalWindow w) => new
    {
        hwnd = w.Hwnd.ToInt64(),
        title = w.Title,
        focused = WindowManager.Focused == w,
        activeTab = w.ActiveTab is null ? -1 : w.Tabs.ToList().IndexOf(w.ActiveTab),
        tabs = w.Tabs.Select(t => new
        {
            title = t.Item.Header?.ToString(),
            zoomed = t.Zoomed,
            panes = t.Terminals.Select(x => new
            {
                title = x.Title,
                focused = t.Focused == x,
                surface = x.Surface != 0,
                width = Math.Round(x.ActualWidth),
                height = Math.Round(x.ActualHeight),
            }).ToArray(),
        }).ToArray(),
    };

    static string Unescape(string s) => s
        .Replace("\\n", "\r")
        .Replace("\\t", "\t")
        .Replace("\\e", "\x1b")
        .Replace("\\\\", "\\");

    static string Ok(object payload)
    {
        var json = JsonSerializer.SerializeToNode(payload)!.AsObject();
        json["ok"] = true;
        return json.ToJsonString();
    }

    static string Error(string message) => JsonSerializer.Serialize(new { ok = false, error = message });
}
