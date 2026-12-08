using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Salon.App.Services;

namespace Salon.App;

/// <summary>The entry point (XAML's generated Main is disabled with DISABLE_XAML_GENERATED_MAIN):
/// one Salon per user. A second launch (Start menu, a notification click) hands its activation to the
/// running instance and exits; the running instance raises <see cref="Reactivated"/>.</summary>
public static class Program
{
    private const string InstanceKey = "Salon";

    /// <summary>Raised on a background thread when another launch was redirected here.</summary>
    public static event EventHandler? Reactivated;

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (RedirectToRunningInstance()) return 0;

        Application.Start(callback =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    /// <summary>True when another instance owns the key and this launch was handed to it.</summary>
    private static bool RedirectToRunningInstance()
    {
        AppInstance keyInstance;
        AppActivationArguments activation;
        try
        {
            activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            keyInstance = AppInstance.FindOrRegisterForKey(InstanceKey);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Without the lifecycle API, run anyway rather than not at all.
            Trace.TraceWarning($"Salon: single-instance check failed: {error.Message}");
            return false;
        }

        if (keyInstance.IsCurrent)
        {
            keyInstance.Activated += (_, _) => Reactivated?.Invoke(null, EventArgs.Empty);
            return false;
        }

        // The standard Windows App SDK pattern: redirect on a worker thread while this STA thread
        // keeps pumping COM (CoWaitForMultipleObjects), so the call can't deadlock.
        using var done = new ManualResetEvent(false);
        _ = Task.Run(() =>
        {
            try
            {
                keyInstance.RedirectActivationToAsync(activation).AsTask().Wait();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Trace.TraceWarning($"Salon: couldn’t hand the launch to the running instance: {error.Message}");
            }
            finally
            {
                done.Set();
            }
        });
        WaitPumping(done);
        return true;
    }

    private static unsafe void WaitPumping(WaitHandle handle)
    {
        const uint CWMO_DEFAULT = 0;
        const uint INFINITE = 0xFFFFFFFF;
        var raw = handle.SafeWaitHandle.DangerousGetHandle();
        Win32.CoWaitForMultipleObjects(CWMO_DEFAULT, INFINITE, 1, &raw, out _);
    }
}
