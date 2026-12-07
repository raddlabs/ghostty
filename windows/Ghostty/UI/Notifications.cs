using Ghostty.Core;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Ghostty.UI;

/// <summary>Desktop notifications (OSC 9 / OSC 777) as Windows toasts.</summary>
internal static class Notifications
{
    static bool _registered;

    public static void Show(string title, string body)
    {
        try
        {
            if (!_registered)
            {
                AppNotificationManager.Default.Register();
                _registered = true;
            }
            var builder = new AppNotificationBuilder();
            if (!string.IsNullOrEmpty(title)) builder.AddText(title);
            if (!string.IsNullOrEmpty(body)) builder.AddText(body);
            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"notification failed: {ex.Message}");
        }
    }

    public static void Unregister()
    {
        if (!_registered) return;
        try { AppNotificationManager.Default.Unregister(); } catch { }
    }
}
