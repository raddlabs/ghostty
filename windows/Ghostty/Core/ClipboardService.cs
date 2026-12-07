using System.Runtime.InteropServices;
using System.Text;
using Ghostty.Native;
using Windows.ApplicationModel.DataTransfer;

namespace Ghostty.Core;

/// <summary>
/// Bridges libghostty clipboard requests to the Windows clipboard. Reads
/// complete asynchronously through ghostty_surface_complete_clipboard_request;
/// requests that libghostty deems unsafe come back through Confirm.
/// </summary>
internal static class ClipboardService
{
    const string TextMime = "text/plain";

    /// <summary>
    /// The selection clipboard: private to this process, like the macOS
    /// app's selection pasteboard. copy-on-select = primary or both writes
    /// it; paste_from_selection (and middle click) reads it.
    /// </summary>
    public static string? Selection { get; private set; }

    public static void BeginRead(ITerminalSurfaceHost host, nint state, bool listOnly, bool selection)
    {
        // Complete on a later dispatcher turn: we're inside a libghostty call.
        GhosttyHost.Dispatcher.TryEnqueue(async () =>
        {
            string? text = null;
            try
            {
                if (selection)
                {
                    text = Selection;
                }
                else
                {
                    var view = Clipboard.GetContent();
                    if (view.Contains(StandardDataFormats.Text))
                        text = await view.GetTextAsync();
                }
            }
            catch (Exception ex)
            {
                GhosttyHost.Log($"clipboard read failed: {ex.Message}");
            }

            if (host.Surface == 0) return;
            Complete(host.Surface, state, text, listOnly, confirmed: false);
        });
    }

    static unsafe void Complete(nint surface, nint state, string? text, bool listOnly, bool confirmed)
    {
        var mime = Encoding.UTF8.GetBytes(TextMime + "\0");
        var data = text is null ? [] : Encoding.UTF8.GetBytes(text);
        fixed (byte* m = mime)
        fixed (byte* d = data)
        {
            var content = new ClipboardContent { Mime = m, Data = d, Len = (nuint)data.Length };
            byte* avail = m;
            var complete = new ClipboardComplete
            {
                Contents = text is null || listOnly ? null : &content,
                ContentsLen = text is null || listOnly ? 0u : 1u,
                Available = text is null ? null : &avail,
                AvailableLen = text is null ? 0u : 1u,
                Confirmed = confirmed ? (byte)1 : (byte)0,
                Remember = 0,
            };
            G.SurfaceCompleteClipboardRequest(surface, &complete, state);
        }
    }

    public static unsafe void Confirm(
        ITerminalSurfaceHost host, ClipboardConfirm* confirm, nint state, ClipboardRequest request)
    {
        // Copy the text now; the pointers are only valid during this call.
        string text = "";
        for (nuint i = 0; i < confirm->ContentsLen; i++)
        {
            var c = confirm->Contents[i];
            var mime = Marshal.PtrToStringUTF8((nint)c.Mime);
            if (mime == TextMime || mime?.StartsWith("text/") == true)
            {
                text = Encoding.UTF8.GetString(c.Data, checked((int)c.Len));
                break;
            }
        }

        GhosttyHost.Dispatcher.TryEnqueue(() => ConfirmOnUi(host, state, request, text));
    }

    static async void ConfirmOnUi(ITerminalSurfaceHost host, nint state, ClipboardRequest request, string text)
    {
        var surface = host.Surface;
        if (surface == 0) return;
        bool ok = await Dialogs.ConfirmClipboardAsync(host.XamlRoot, text, request);
        if (host.Surface == 0) return;
        if (ok)
            Complete(surface, state, text, listOnly: false, confirmed: true);
        else
            G.SurfaceDenyClipboardRequest(surface, state);
    }

    public static unsafe void Write(ITerminalSurfaceHost? host, ClipboardContent* contents, nuint count, bool confirm, bool selection)
    {
        string? text = null;
        for (nuint i = 0; i < count; i++)
        {
            var c = contents[i];
            var mime = Marshal.PtrToStringUTF8((nint)c.Mime);
            if (mime is null || mime == TextMime || mime.StartsWith("text/plain"))
            {
                text = Encoding.UTF8.GetString(c.Data, checked((int)c.Len));
                break;
            }
        }
        if (text is null) return;

        GhosttyHost.Dispatcher.TryEnqueue(() => WriteOnUi(host, text, confirm, selection));
    }

    static async void WriteOnUi(ITerminalSurfaceHost? host, string text, bool confirm, bool selection)
    {
        if (confirm && host is not null &&
            !await Dialogs.ConfirmClipboardAsync(host.XamlRoot, text, ClipboardRequest.Osc52Write))
            return;
        if (selection) Selection = text;
        else SetText(text);
    }

    public static void SetText(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"clipboard write failed: {ex.Message}");
        }
    }
}
