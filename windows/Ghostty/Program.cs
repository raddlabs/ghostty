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
        ResetPSModulePath();

        // CLI actions (`Ghostty.exe +version`, `+new-window`, `--help`)
        // run and exit without starting the UI; libghostty needs the deeper
        // stack here too. Detected as libghostty does: `+name`, `--version`,
        // `--help` or `-h` before any `-e` (after it, they're the command's).
        if (args.TakeWhile(a => a != "-e").Any(a => a.StartsWith('+') || a is "--version" or "--help" or "-h"))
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

    /// <summary>
    /// Started from PowerShell 7, Ghostty inherits a PSModulePath that puts
    /// 7's module folders first. Windows PowerShell 5.1 started from that
    /// loads 7's modules and fails: no PSReadLine, not even
    /// Get-ExecutionPolicy. pwsh 7 strips its folders when it starts
    /// powershell.exe itself; Ghostty sits in between, so restore the value
    /// a fresh logon has (each PowerShell adds its own folders on
    /// startup).
    /// </summary>
    static void ResetPSModulePath()
    {
        var current = Environment.GetEnvironmentVariable("PSModulePath");
        if (string.IsNullOrEmpty(current)) return;
        bool fromPwsh7 = current.Split(';').Any(p =>
            p.Contains(@"\PowerShell\", StringComparison.OrdinalIgnoreCase)
            || p.Contains(@"\microsoft.powershell_", StringComparison.OrdinalIgnoreCase));
        if (!fromPwsh7) return;
        var fresh = Environment.GetEnvironmentVariable("PSModulePath", EnvironmentVariableTarget.User)
            ?? Environment.GetEnvironmentVariable("PSModulePath", EnvironmentVariableTarget.Machine);
        Environment.SetEnvironmentVariable("PSModulePath", fresh);
    }
}
