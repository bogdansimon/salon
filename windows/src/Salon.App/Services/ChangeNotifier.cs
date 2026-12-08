using System.Diagnostics;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Salon.Core.Models;

namespace Salon.App.Services;

/// <summary>The optional "painting changed" notification (off by default), through the Windows App SDK's
/// <see cref="AppNotificationManager"/>. Port of <c>ChangeNotifier</c>: the title, then "artist, date".</summary>
public static class ChangeNotifier
{
    private const string Tag = "salon.change";
    private static bool registered;

    /// <summary>Raised (on a background thread) when the user clicks a notification while Salon runs.</summary>
    public static event EventHandler? Invoked;

    /// <summary>Registers once at start. Windows needs no permission prompt: the user controls
    /// notifications in Settings › System › Notifications.</summary>
    public static void Install()
    {
        if (registered) return;
        try
        {
            var manager = AppNotificationManager.Default;
            // Subscribe before Register, so a click is routed to this process.
            manager.NotificationInvoked += OnInvoked;
            manager.Register();
            registered = true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: notifications unavailable: {error.Message}");
        }
    }

    /// <summary>Called on quit.</summary>
    public static void Uninstall()
    {
        if (!registered) return;
        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: couldn’t unregister notifications: {error.Message}");
        }
        registered = false;
    }

    public static void Post(Artwork artwork)
    {
        if (!registered) return;
        try
        {
            var builder = new AppNotificationBuilder().AddText(artwork.Title);
            var body = string.Join(", ", new[] { artwork.Artist, artwork.Date }.Where(part => part is not null));
            if (body.Length > 0) builder.AddText(body);
            var notification = builder.BuildNotification();
            // One at a time: a new change replaces the previous notification.
            notification.Tag = Tag;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: couldn’t show the notification: {error.Message}");
        }
    }

    private static void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        Invoked?.Invoke(null, EventArgs.Empty);
}
