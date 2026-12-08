using System.Diagnostics;
using System.Windows.Input;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Services;
using Salon.App.Views;
using Salon.Core.Storage;

namespace Salon.App;

/// <summary>The tray app: no window at launch, a tray icon whose left click toggles the card and whose
/// right click offers Next work, Pause/Resume, Collection…, Settings… and Quit Salon. Collection and Settings
/// are created on demand, re-activated if already open and recreated after they are closed.
/// The process lives until Quit (<see cref="DispatcherShutdownMode.OnExplicitShutdown"/>).</summary>
public partial class App : Application
{
    /// <summary>A click on the tray icon that closed the card (by taking its focus) must not reopen it.</summary>
    private const long ReopenGuardMilliseconds = 400;

    private AppModel? model;
    private TaskbarIcon? tray;
    private MenuFlyoutItem? pauseItem;
    private CardWindow? card;
    private CollectionWindow? collection;
    private SettingsWindow? settingsWindow;
    private long cardDeactivatedAt = long.MinValue / 2;
    private bool quitting;

    public App()
    {
        InitializeComponent();
        // Closing the last window (Settings, Collection) must not end a tray app.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Trace.TraceError($"Salon: unobserved task exception: {e.Exception}");
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        var dryRun = Environment.GetCommandLineArgs().Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
        model = new AppModel(new AppPaths(AppLocation.DataFolder), queue, dryRun);
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppModel.IsPaused) or nameof(AppModel.Settings) or "" or null) UpdatePauseItem();
        };
        model.ThemeChanged += (_, _) => UpdateTrayIcon();

        CreateTray();
        // Start scheduling at launch, not when the card first opens.
        model.Start();

        Program.Reactivated += (_, _) => queue.TryEnqueue(ShowCard);
        ChangeNotifier.Invoked += (_, _) => queue.TryEnqueue(ShowCard);
    }

    // MARK: Tray

    private void CreateTray()
    {
        pauseItem = new MenuFlyoutItem { Command = new RelayCommand(() => model?.TogglePause()) };
        UpdatePauseItem();
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = "Next work", Command = new RelayCommand(() => model?.Next()) });
        menu.Items.Add(pauseItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Collection…", Command = new RelayCommand(ShowCollection) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Settings…", Command = new RelayCommand(() => ShowSettings(null)) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Quit Salon", Command = new RelayCommand(Quit) });

        tray = new TaskbarIcon
        {
            ToolTipText = "Salon",
            ContextFlyout = menu,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(ToggleCard),
        };
        UpdateTrayIcon();
        // No efficiency mode: it would throttle the wallpaper renders.
        tray.ForceCreate(false);
    }

    private void UpdatePauseItem()
    {
        if (pauseItem is null || model is null) return;
        pauseItem.Text = model.IsPaused ? "Resume" : "Pause";
    }

    /// <summary>A light taskbar gets the icon with the dark glyph (TrayIconLight), a dark one the light glyph.</summary>
    private void UpdateTrayIcon()
    {
        if (tray is null || model is null) return;
        var name = model.TaskbarUsesLightTheme ? "TrayIconLight.ico" : "TrayIconDark.ico";
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        try
        {
            var previous = tray.Icon;
            tray.Icon = new System.Drawing.Icon(path);
            previous?.Dispose();
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Salon: couldn’t load the tray icon {path}: {error.Message}");
        }
    }

    // MARK: Windows

    private CardWindow Card()
    {
        if (card is not null) return card;
        var window = new CardWindow(model!);
        window.OpenCollectionRequested += (_, _) =>
        {
            window.HideCard();
            ShowCollection();
        };
        window.OpenSettingsRequested += (_, _) =>
        {
            window.HideCard();
            ShowSettings(model?.Phase.Kind == PhaseKind.Failed ? "sources" : null);
        };
        window.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) cardDeactivatedAt = Environment.TickCount64;
        };
        window.Closed += (_, _) =>
        {
            if (card == window) card = null;
        };
        card = window;
        return window;
    }

    private void ToggleCard()
    {
        if (model is null || quitting) return;
        if (card is { IsCardVisible: true })
        {
            card.HideCard();
            return;
        }
        // The click on the icon took focus from the open card, which hid itself: leave it closed.
        if (Environment.TickCount64 - cardDeactivatedAt < ReopenGuardMilliseconds) return;
        Card().ShowNearTray();
    }

    private void ShowCard()
    {
        if (model is null || quitting) return;
        Card().ShowNearTray();
    }

    private void ShowCollection()
    {
        if (model is null || quitting) return;
        if (collection is null)
        {
            var window = new CollectionWindow(model);
            window.Closed += (_, _) =>
            {
                if (collection == window) collection = null;
            };
            collection = window;
        }
        Bring(collection);
    }

    private void ShowSettings(string? pane)
    {
        if (model is null || quitting) return;
        if (settingsWindow is null)
        {
            var window = new SettingsWindow(model);
            window.Closed += (_, _) =>
            {
                if (settingsWindow == window) settingsWindow = null;
            };
            settingsWindow = window;
        }
        if (pane is not null) settingsWindow.ShowPane(pane);
        Bring(settingsWindow);
        // The user may have changed it in Windows since the window last showed it.
        _ = model.RefreshLaunchAtLoginAsync();
    }

    /// <summary>Restores a minimised window and brings it to the front.</summary>
    private static void Bring(Window window)
    {
        try
        {
            if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: couldn’t restore the window: {error.Message}");
        }
        window.Activate();
    }

    // MARK: Quit

    private void Quit()
    {
        if (quitting) return;
        quitting = true;
        model?.Shutdown();
        if (tray is not null)
        {
            var icon = tray.Icon;
            tray.Dispose();
            icon?.Dispose();
            tray = null;
        }
        foreach (var window in new Window?[] { card, collection, settingsWindow })
        {
            try { window?.Close(); }
            catch (Exception error) when (error is not OutOfMemoryException) { Trace.TraceWarning($"Salon: closing a window failed: {error.Message}"); }
        }
        Exit();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // A tray app that dies silently stops changing the wallpaper: log and keep running.
        Trace.TraceError($"Salon: unhandled exception: {e.Exception}");
        e.Handled = true;
    }

    /// <summary>The tray menu calls commands, not Click handlers (H.NotifyIcon's PopupMenu mode).</summary>
    private sealed partial class RelayCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => execute();
    }
}
