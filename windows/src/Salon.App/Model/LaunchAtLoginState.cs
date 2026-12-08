namespace Salon.App.Model;

/// <summary>The startup task's state as Settings › General shows it. <see cref="DisabledByUser"/> means the user
/// turned it off in Windows (Settings › Apps › Startup): only they can turn it back on there.
/// <see cref="Unavailable"/>: running unpackaged, or the startup task is missing.</summary>
public enum LaunchAtLoginState { Enabled, Disabled, DisabledByUser, DisabledByPolicy, Unavailable }
