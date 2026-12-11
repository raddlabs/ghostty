using Ghostty.Core;
using Ghostty.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Ghostty;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            GhosttyHost.Log($"unhandled exception: {e.Exception}");
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            GhosttyHost.Actions = WindowManager.Instance;
            GhosttyHost.Initialize(DispatcherQueue.GetForCurrentThread());
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"startup failed: {ex}");
            StartupError.Show(ex);
            return;
        }

        var first = WindowManager.NewWindow();
        GhosttyHost.Reloaded += WindowManager.ShowConfigErrors;
        // Once the window has a XamlRoot to host the dialog.
        if (first.Content is FrameworkElement root)
            root.Loaded += (_, _) => WindowManager.ShowConfigErrors();
        TestPipe.StartIfEnabled();
        Instance.Serve(DispatcherQueue.GetForCurrentThread(), WindowManager.HandleRequest);
    }
}
