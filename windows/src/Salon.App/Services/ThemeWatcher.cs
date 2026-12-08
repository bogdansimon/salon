using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace Salon.App.Services;

/// <summary>Follows the system theme: the app theme (for the neutral mat and previews) and the taskbar theme
/// (for the tray icon variant). <see cref="Changed"/> is raised on the UI thread when either changes.</summary>
public sealed partial class ThemeWatcher : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly DispatcherQueue dispatcher;
    /// <summary>Kept alive for its event; a collected UISettings stops reporting changes.</summary>
    private readonly UISettings uiSettings = new();

    public ThemeWatcher(DispatcherQueue dispatcher)
    {
        this.dispatcher = dispatcher;
        IsDarkTheme = ReadDarkTheme();
        TaskbarUsesLightTheme = ReadTaskbarLight();
        uiSettings.ColorValuesChanged += OnColorValuesChanged;
        // Belt and braces: the taskbar-only theme switch arrives as WM_SETTINGCHANGE "ImmersiveColorSet".
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    /// <summary>The app theme is dark ("Choose your app mode: Dark").</summary>
    public bool IsDarkTheme { get; private set; }

    /// <summary>The taskbar is light ("Choose your Windows mode: Light"): use the tray icon with the dark glyph.</summary>
    public bool TaskbarUsesLightTheme { get; private set; }

    public event EventHandler? Changed;

    private void OnColorValuesChanged(UISettings sender, object args) => dispatcher.TryEnqueue(Refresh);

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            dispatcher.TryEnqueue(Refresh);
    }

    private void Refresh()
    {
        var dark = ReadDarkTheme();
        var taskbarLight = ReadTaskbarLight();
        if (dark == IsDarkTheme && taskbarLight == TaskbarUsesLightTheme) return;
        IsDarkTheme = dark;
        TaskbarUsesLightTheme = taskbarLight;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool ReadDarkTheme()
    {
        try
        {
            var background = uiSettings.GetColorValue(UIColorType.Background);
            // The app background is black in dark mode and white in light mode.
            return (5 * background.G + 2 * background.R + background.B) <= 8 * 128;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static bool ReadTaskbarLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        uiSettings.ColorValuesChanged -= OnColorValuesChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Changed = null;
    }
}
