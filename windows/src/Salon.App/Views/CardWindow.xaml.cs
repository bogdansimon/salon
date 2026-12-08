using System.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Salon.App.Model;
using Salon.App.Themes;
using Salon.App.Views.Components;
using Salon.Core.Scheduling;
using Windows.Graphics;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Salon.App.Views;

/// <summary>The tray card (PopoverView + CardToolbar). A borderless, non-resizable, always-on-top window that
/// opens above the tray (against the taskbar edge), fits its content up to the work area minus 48 px and
/// hides when it loses focus.</summary>
public sealed partial class CardWindow : Window
{
    /// <summary>The toolbar's height: 36 px buttons, 6 px padding above and below, a 1 px rule.</summary>
    private const double ToolbarHeight = 36 + 12 + 1;
    /// <summary>Space between the card and the taskbar / screen edges, as Windows' own flyouts.</summary>
    private const double EdgeMargin = 12;
    private const double ScreenMargin = 48;

    private readonly AppModel _model;
    private readonly OverlappedPresenter _presenter;
    private readonly bool _animations = new UISettings().AnimationsEnabled;
    private UIElement? _shownState;
    private Guid? _shownEntryId;
    private DateTimeOffset _hiddenByDeactivationAt = DateTimeOffset.MinValue;
    private DisplayArea? _display;

    public CardWindow(AppModel model)
    {
        _model = model;
        InitializeComponent();
        Title = "Salon";

        _presenter = OverlappedPresenter.Create();
        _presenter.IsResizable = false;
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = false;
        _presenter.IsAlwaysOnTop = true;
        _presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(_presenter);
        AppWindow.IsShownInSwitchers = false;
        // Alt+F4 hides the card instead of destroying it; the shell keeps one instance.
        AppWindow.Closing += (_, args) =>
        {
            args.Cancel = true;
            HideCard();
        };

        var hwnd = WindowHelpers.Handle(this);
        UiNative.RoundCorners(hwnd);
        ApplyBorderColor();
        Root.ActualThemeChanged += (_, _) =>
        {
            ApplyBorderColor();
            UpdateToolbar();
        };

        foreach (var state in new UIElement[] { IdleState, LoadingState, FailedState, EmptyState })
        {
            state.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(600) };
        }

        NextButton.Click += (_, _) => _model.Next();
        SaveButton.Click += (_, _) => { if (_model.Current is { } entry) _model.ToggleKeep(entry); };
        PauseButton.Click += (_, _) => _model.TogglePause();
        CollectionButton.Click += (_, _) =>
        {
            HideCard();
            OpenCollectionRequested?.Invoke(this, EventArgs.Empty);
        };
        SettingsButton.Click += (_, _) => OpenSettings();
        FailedState.CheckSourcesRequested += (_, _) => OpenSettings();

        CardHost.SizeChanged += (_, _) => UpdateBounds();
        Root.KeyDown += OnKeyDown;
        Activated += OnActivated;
        _model.PropertyChanged += OnModelChanged;

        Refresh();
    }

    /// <summary>Toolbar "Collection".</summary>
    public event EventHandler? OpenCollectionRequested;

    /// <summary>Toolbar "Settings", and "Check sources in Settings…".</summary>
    public event EventHandler? OpenSettingsRequested;

    public bool IsCardVisible => AppWindow.IsVisible;

    /// <summary>Shows the card above the tray, against the taskbar edge of the display under the pointer,
    /// and activates it. A click on the tray icon while the card is open first deactivates (hides) it;
    /// a show within 300 ms of that is taken as the same click closing it.</summary>
    public void ShowNearTray()
    {
        if (DateTimeOffset.Now - _hiddenByDeactivationAt < TimeSpan.FromMilliseconds(300))
        {
            _hiddenByDeactivationAt = DateTimeOffset.MinValue;
            return;
        }

        _display = DisplayUnderPointer();
        Refresh();
        CardScroll.ChangeView(null, 0, null, true);
        if (CardHost.ActualHeight <= 0) CardHost.Measure(new Windows.Foundation.Size(PopoverWidth, double.PositiveInfinity));
        UpdateBounds();
        AppWindow.Show(true);
        Activate();
        if (_model.Phase.Kind == PhaseKind.Failed) FailedState.FocusDefault();
    }

    public void HideCard()
    {
        if (AppWindow.IsVisible) AppWindow.Hide();
    }

    private static double PopoverWidth => Tokens.Double("SalonPopoverWidth", 360);

    private void OpenSettings()
    {
        HideCard();
        OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated || !AppWindow.IsVisible) return;
        _hiddenByDeactivationAt = DateTimeOffset.Now;
        HideCard();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        HideCard();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case null or "" or nameof(AppModel.Phase) or nameof(AppModel.Current) or nameof(AppModel.History)
                or nameof(AppModel.IsPaused) or nameof(AppModel.Settings) or nameof(AppModel.RetryMinutes)
                or nameof(AppModel.NextNumber) or nameof(AppModel.IsFirstRun):
                Refresh();
                break;
        }
    }

    /// <summary>Shows the state for the model's phase and updates the toolbar.</summary>
    private void Refresh()
    {
        UIElement state;
        switch (_model.Phase.Kind)
        {
            case PhaseKind.Loading:
                LoadingState.Update(_model);
                state = LoadingState;
                break;
            case PhaseKind.Failed:
                FailedState.Update(_model);
                state = FailedState;
                break;
            default:
                if (_model.Current is { } entry)
                {
                    IdleState.Update(_model, entry);
                    state = IdleState;
                }
                else
                {
                    EmptyState.Update(_model);
                    state = EmptyState;
                }
                break;
        }

        var entryId = state == IdleState ? _model.Current?.Id : null;
        if (state != _shownState || entryId != _shownEntryId) Crossfade(state);
        _shownState = state;
        _shownEntryId = entryId;
        UpdateToolbar();
    }

    /// <summary>The new state fades in over 0.6 s (instantly with animations turned off).</summary>
    private void Crossfade(UIElement state)
    {
        foreach (var other in new UIElement[] { IdleState, LoadingState, FailedState, EmptyState })
        {
            if (other != state) other.Visibility = Visibility.Collapsed;
        }
        if (!_animations || !AppWindow.IsVisible)
        {
            state.Opacity = 1;
            state.Visibility = Visibility.Visible;
            return;
        }
        state.Opacity = 0;
        state.Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => state.Opacity = 1);
    }

    private void UpdateToolbar()
    {
        var phase = _model.Phase.Kind;
        var busy = phase != PhaseKind.Idle;
        var entry = _model.Current;
        var kept = entry?.IsKept ?? false;

        NextButton.IsEnabled = !busy;
        var shortcut = _model.Settings.NextShortcut is { } s ? $" ({s.DisplayString})" : "";
        ToolTipService.SetToolTip(NextButton, "Hang a new work now" + shortcut);

        SaveButton.Visibility = phase == PhaseKind.Failed ? Visibility.Collapsed : Visibility.Visible;
        SaveButton.IsEnabled = !busy && entry is not null;
        SaveText.Text = kept ? "Saved" : "Save";
        if (kept && entry is not null)
        {
            SaveButton.Foreground = Accent.Brush(entry.Palette, Root);
            SaveButton.Background = Accent.SoftBrush(entry.Palette, Root);
            SaveIcon.Fill = Accent.Brush(entry.Palette, Root);
        }
        else
        {
            SaveButton.ClearValue(Control.ForegroundProperty);
            SaveButton.ClearValue(Control.BackgroundProperty);
            SaveIcon.Fill = null;
        }
        ToolTipService.SetToolTip(SaveButton, kept ? "Remove from your saved works" : "Save this work to your collection");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SaveButton, kept ? "Saved" : "Save");

        var paused = _model.IsPaused;
        PauseIcon.Visibility = paused ? Visibility.Collapsed : Visibility.Visible;
        PlayIcon.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        var pauseHelp = paused
            ? $"Resume changing: {_model.Settings.ResumeFrequency.Title().ToLowerInvariant()}"
            : "Pause changing";
        ToolTipService.SetToolTip(PauseButton, pauseHelp);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PauseButton, paused ? "Resume changing" : "Pause changing");
    }

    /// <summary>Fits the window to its content, capped to the work area minus 48 px, anchored to the
    /// taskbar corner of the display (bottom-right for a bottom taskbar, top-right for a top one, …).</summary>
    private void UpdateBounds()
    {
        var display = _display ?? DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var scale = WindowHelpers.Scale(display);
        var work = display.WorkArea;
        var outer = display.OuterBounds;

        var contentHeight = Math.Max(CardHost.ActualHeight, CardHost.DesiredSize.Height);
        if (contentHeight <= 0) contentHeight = 400;
        var maxHeight = work.Height / scale - ScreenMargin;
        var height = Math.Min(contentHeight + ToolbarHeight, maxHeight);

        var w = (int)Math.Round(PopoverWidth * scale);
        var h = (int)Math.Round(height * scale);
        var margin = (int)Math.Round(EdgeMargin * scale);

        // Where the taskbar is: the side where the work area stops short of the monitor.
        var taskbarTop = work.Y > outer.Y;
        var taskbarLeft = work.X > outer.X;
        var x = taskbarLeft ? work.X + margin : work.X + work.Width - w - margin;
        var y = taskbarTop ? work.Y + margin : work.Y + work.Height - h - margin;
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
    }

    private static DisplayArea DisplayUnderPointer()
    {
        if (UiNative.GetCursorPos(out var point))
            return DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary);
        return DisplayArea.Primary;
    }

    private void ApplyBorderColor() =>
        UiNative.SetBorderColor(WindowHelpers.Handle(this), Tokens.ThemeColor("SalonRuleColor", Accent.IsDark(Root)));
}
