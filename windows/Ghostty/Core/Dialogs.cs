using Ghostty.Native;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ghostty.Core;

/// <summary>Modal dialogs, with the same wording as the macOS app.</summary>
internal static class Dialogs
{
    static bool _open;

    public static async Task<bool> ConfirmClipboardAsync(XamlRoot? root, string contents, ClipboardRequest request)
    {
        if (root is null) return false;

        bool paste = request == ClipboardRequest.Paste;
        bool read = request is ClipboardRequest.Osc52Read or ClipboardRequest.KittyRead;
        string message = paste
            ? "Pasting this text to the terminal may be dangerous as it looks like some commands may be executed."
            : read
                ? "An application is attempting to read from the clipboard.\nThe current clipboard contents are shown below."
                : "An application is attempting to write to the clipboard.\nThe content to write is shown below.";

        var preview = new TextBox
        {
            Text = contents,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            MaxHeight = 240,
            MinWidth = 420,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = paste ? "Warning: Potentially Unsafe Paste" : "Authorize Clipboard Access",
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    preview,
                },
            },
            PrimaryButtonText = paste ? "Paste" : "Allow",
            CloseButtonText = paste ? "Cancel" : "Deny",
            DefaultButton = ContentDialogButton.Close,
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public static async Task<bool> ConfirmAsync(
        XamlRoot? root, string title, string message, string confirm, string cancel = "Cancel")
    {
        if (root is null) return true;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirm,
            CloseButtonText = cancel,
            DefaultButton = ContentDialogButton.Primary,
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>Only one ContentDialog may be open per thread.</summary>
    static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        while (_open) await Task.Delay(50);
        _open = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _open = false;
        }
    }
}
