using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Ghostty;

/// <summary>
/// Custom entry point. libghostty runs on the UI thread (ghostty_app_tick,
/// key input, config loading) and needs a deeper stack than the 1.5 MB
/// the .NET apphost reserves, especially in Debug builds; Ghostty's other
/// hosts give it 8 MB or more. So the XAML dispatcher runs on a dedicated
/// STA thread with a 16 MB stack.
/// </summary>
public static class Program
{
    const int UiStackSize = 16 * 1024 * 1024;

    [STAThread]
    static void Main()
    {
        var args = Environment.GetCommandLineArgs()[1..];

        // CLI actions (`Ghostty.exe +version`, `+new-window`) run and exit
        // without starting the UI. libghostty needs the deeper stack here
        // too.
        if (args.Length > 0 && args[0].StartsWith('+'))
        {
            var cli = new Thread(Core.Instance.RunCli, UiStackSize) { Name = "Ghostty CLI" };
            cli.Start();
            cli.Join();
            return;
        }

        // A second plain launch opens a window in the running instance.
        if (Core.Instance.ForwardOrClaim(args))
        {
            Core.AppLog.Write("exit: forwarded to the running instance");
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        var ui = new Thread(() =>
        {
            Application.Start(p =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
            Core.AppLog.Write("exit: Application.Start returned");
        }, UiStackSize)
        {
            Name = "Ghostty UI",
        };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        Core.AppLog.Write("exit: UI thread finished");
    }
}
