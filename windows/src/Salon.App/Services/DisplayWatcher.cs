using Microsoft.UI.Dispatching;
using Microsoft.Win32;

namespace Salon.App.Services;

/// <summary>Reports display changes (a monitor added or removed, a resolution or scaling change, the taskbar
/// moved or resized) on the UI thread, so the model can re-render (debounced 350 ms there).
/// The counterpart of <c>NSApplication.didChangeScreenParametersNotification</c>.</summary>
public sealed partial class DisplayWatcher : IDisposable
{
    private readonly DispatcherQueue dispatcher;
    private string layout;

    public DisplayWatcher(DispatcherQueue dispatcher)
    {
        this.dispatcher = dispatcher;
        layout = ReadLayout();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public event EventHandler? Changed;

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => dispatcher.TryEnqueue(() =>
    {
        layout = ReadLayout();
        Changed?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>A moved or resized taskbar changes the work area (SPI_SETWORKAREA, category Desktop). Setting the
    /// wallpaper raises the same category, so only a real change of the monitor layout counts; otherwise every
    /// re-render would trigger the next one.</summary>
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.Desktop) return;
        dispatcher.TryEnqueue(() =>
        {
            var current = ReadLayout();
            if (current == layout) return;
            layout = current;
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    private static string ReadLayout()
    {
        try
        {
            return Win32.MonitorLayoutSignature();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return "";
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Changed = null;
    }
}
