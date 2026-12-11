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

    /// <summary>
    /// The configuration errors window (ConfigurationErrorsView.swift): the
    /// Mac's text, the errors in a scrollable selectable list, and
    /// "Reload Configuration" / "Ignore". Returns true for Reload.
    /// </summary>
    public static async Task<bool> ConfigErrorsAsync(XamlRoot? root, IReadOnlyList<string> errors)
    {
        if (root is null || errors.Count == 0) return false;
        var verb = errors.Count == 1 ? "error was" : "errors were";
        var body = new StackPanel { Spacing = 12, MaxWidth = 560 };
        body.Children.Add(new TextBlock
        {
            Text = $"{errors.Count} {verb} found while loading the configuration. " +
                   "Please review the errors below and reload your configuration or ignore the erroneous lines.",
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = 280,
            Content = new TextBlock
            {
                Text = string.Join("\n", errors),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
            },
        });
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Configuration Errors",
            Content = body,
            PrimaryButtonText = "Reload Configuration",
            CloseButtonText = "Ignore",
            DefaultButton = ContentDialogButton.Close,
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    public static async Task InfoAsync(XamlRoot? root, string title, string message)
    {
        if (root is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close,
        };
        await ShowAsync(dialog);
    }

    static ContentDialog? _current;
    static ContentDialogResult? _forced;

    /// <summary>The title of the open dialog, if any (for tests).</summary>
    public static string? CurrentTitle => _current?.Title as string;

    /// <summary>Answer the open dialog programmatically (for tests).</summary>
    public static bool Answer(bool primary)
    {
        if (_current is null) return false;
        _forced = primary ? ContentDialogResult.Primary : ContentDialogResult.None;
        _current.Hide();
        return true;
    }

    /// <summary>Only one ContentDialog may be open per thread.</summary>
    static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        while (_open) await Task.Delay(50);
        _open = true;
        // Match the window's light/dark theme (it follows the terminal
        // background), not the system app theme.
        if (dialog.XamlRoot?.Content is FrameworkElement root)
            dialog.RequestedTheme = root.ActualTheme;
        _current = dialog;
        _forced = null;
        try
        {
            var result = await dialog.ShowAsync();
            return _forced ?? result;
        }
        finally
        {
            _current = null;
            _open = false;
        }
    }
}
