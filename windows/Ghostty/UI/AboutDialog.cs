using System.Reflection;
using Ghostty.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Ghostty.UI;

/// <summary>About Ghostty, labelled as the unofficial Windows port.</summary>
internal static class AboutDialog
{
    public static async void Show(TerminalWindow window)
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "dev";
        var icon = new Image
        {
            Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Ghostty-256.png"))),
            Width = 96,
            Height = 96,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock
        {
            Text = "Ghostty",
            FontSize = 24,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Fast, native, feature-rich terminal emulator pushing modern features.",
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Opacity = 0.8,
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"Unofficial Windows port {version}",
            HorizontalAlignment = HorizontalAlignment.Center,
            Opacity = 0.8,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "This is an unofficial port maintained by raddlabs. It is not affiliated with or endorsed by the Ghostty project. Report problems at github.com/raddlabs/ghostty, not to upstream.",
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            FontSize = 12,
            Opacity = 0.6,
            MaxWidth = 360,
        });
        var links = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 8 };
        links.Children.Add(new HyperlinkButton { Content = "Docs", NavigateUri = new Uri("https://ghostty.org/docs") });
        links.Children.Add(new HyperlinkButton { Content = "Windows port", NavigateUri = new Uri("https://github.com/raddlabs/ghostty") });
        links.Children.Add(new HyperlinkButton { Content = "Upstream", NavigateUri = new Uri("https://github.com/ghostty-org/ghostty") });
        panel.Children.Add(links);

        var dialog = new ContentDialog
        {
            XamlRoot = window.Content.XamlRoot,
            Content = panel,
            CloseButtonText = "OK",
        };
        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"about dialog: {ex.Message}");
        }
    }
}
