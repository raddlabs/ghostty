using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ghostty.UI;

/// <summary>Shown when libghostty can't start (missing DLL, no OpenGL 4.3...).</summary>
internal static class StartupError
{
    public static void Show(Exception ex)
    {
        var window = new Window { Title = "Ghostty" };
        var text = ex switch
        {
            DllNotFoundException => "ghostty-internal.dll could not be loaded. Reinstall Ghostty.",
            _ => ex.Message,
        };
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "Ghostty failed to start", FontSize = 20 });
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock
        {
            Text = $"Logs: {Core.AppLog.Directory}",
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Opacity = 0.7,
        });
        var close = new Button { Content = "Close" };
        close.Click += (_, _) => window.Close();
        panel.Children.Add(close);
        window.Content = panel;
        window.Closed += (_, _) => Application.Current.Exit();
        window.Activate();
    }
}
