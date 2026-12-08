using System.Text.Json.Serialization;
using Salon.App.Model;
using Salon.Core.Storage;
using Windows.ApplicationModel;

namespace Salon.App.Services;

/// <summary>Launch at login through the package's <c>windows.startupTask</c> extension (TaskId "SalonStartup").
/// Windows owns this state (the user can also change it in Settings › Apps › Startup or Task Manager),
/// so it is read from there rather than stored in settings. Port of <c>LaunchAtLogin</c> (SMAppService).
/// Unavailable when the app runs unpackaged.</summary>
public static class LaunchAtLogin
{
    public const string TaskId = "SalonStartup";

    public static async Task<LaunchAtLoginState> StateAsync()
    {
        if (!AppLocation.IsPackaged) return LaunchAtLoginState.Unavailable;
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            return Map(task.State);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return LaunchAtLoginState.Unavailable;
        }
    }

    /// <summary>Turns it on (<c>RequestEnableAsync</c>; Windows won't re-enable a task the user turned off
    /// in Settings, and reports <see cref="LaunchAtLoginState.DisabledByUser"/>) or off. Returns the new state.</summary>
    public static async Task<LaunchAtLoginState> SetAsync(bool enabled)
    {
        if (!AppLocation.IsPackaged) return LaunchAtLoginState.Unavailable;
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            if (enabled) return Map(await task.RequestEnableAsync());
            task.Disable();
            return Map(task.State);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return LaunchAtLoginState.Unavailable;
        }
    }

    /// <summary>On by default: turned on once, on the first launch. If the user turns it off later, it stays off.
    /// "Applied" is remembered in <c>app.json</c> in the data folder (<see cref="AppFlags"/>), next to settings.json.</summary>
    public static async Task ApplyDefaultOnceAsync(string flagsFile)
    {
        if (!AppLocation.IsPackaged) return;
        var file = new JsonFile<AppFlags>(flagsFile);
        var flags = file.Load() ?? new AppFlags();
        if (flags.LaunchAtLoginDefaultApplied) return;
        flags.LaunchAtLoginDefaultApplied = true;
        file.Save(flags);
        // Only a task that was never touched (SMAppService's .notRegistered): never override the user or a policy.
        if (await StateAsync() == LaunchAtLoginState.Disabled) await SetAsync(true);
    }

    private static LaunchAtLoginState Map(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => LaunchAtLoginState.Enabled,
        StartupTaskState.DisabledByUser => LaunchAtLoginState.DisabledByUser,
        StartupTaskState.DisabledByPolicy => LaunchAtLoginState.DisabledByPolicy,
        _ => LaunchAtLoginState.Disabled,
    };
}

/// <summary>App-level flags that are neither settings nor state (<c>app.json</c>, Windows only).</summary>
public sealed class AppFlags
{
    [JsonPropertyName("launchAtLoginDefaultApplied")]
    public bool LaunchAtLoginDefaultApplied { get; set; }
}
