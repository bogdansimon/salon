using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Views.Components;
using Salon.Core.Scheduling;
using Salon.Core.Storage;

namespace Salon.App.Views.Settings;

/// <summary>Settings › General (Swift's GeneralSettings).</summary>
public sealed partial class GeneralPane : UserControl, ISettingsPane
{
    private static readonly ChangeFrequency[] Frequencies =
        [ChangeFrequency.Daily, ChangeFrequency.EveryTwoDays, ChangeFrequency.Weekly, ChangeFrequency.Monthly, ChangeFrequency.Never];

    private readonly AppModel _model;
    private bool _updating;
    private GlobalShortcut? _shortcutBeforeRecording;
    private bool _recording;

    public GeneralPane(AppModel model)
    {
        _model = model;
        InitializeComponent();
        foreach (var frequency in Frequencies) FrequencyBox.Items.Add(frequency.Title());

        LaunchToggle.Toggled += async (_, _) =>
        {
            if (_updating) return;
            try { await _model.SetLaunchAtLoginAsync(LaunchToggle.IsOn); }
            catch (Exception) { }
            Refresh();
        };
        StartupLink.Click += (_, _) => Launch.OpenUri("ms-settings:startupapps");
        FrequencyBox.SelectionChanged += (_, _) =>
        {
            if (_updating || FrequencyBox.SelectedIndex < 0) return;
            _model.Settings = _model.Settings with { ChangeFrequency = Frequencies[FrequencyBox.SelectedIndex] };
        };
        TimeBox.SelectedTimeChanged += (_, args) =>
        {
            if (_updating || args.NewTime is not { } time) return;
            _model.Settings = _model.Settings with { ChangeTime = new TimeOfDay(time.Hours, time.Minutes) };
        };
        NotifyToggle.Toggled += (_, _) =>
        {
            if (_updating) return;
            _model.Settings = _model.Settings with { NotifyOnChange = NotifyToggle.IsOn };
        };

        // While recording, the hotkey is unregistered (the shortcut set to none) so the current one can be typed
        // again; Esc puts it back.
        Recorder.RecordingChanged += (_, recording) =>
        {
            if (recording)
            {
                _recording = true;
                _shortcutBeforeRecording = _model.Settings.NextShortcut;
                _model.Settings = _model.Settings with { NextShortcut = null };
            }
            else if (_recording)
            {
                _recording = false;
                _model.Settings = _model.Settings with { NextShortcut = _shortcutBeforeRecording };
            }
        };
        Recorder.ShortcutChanged += (_, shortcut) =>
        {
            _recording = false;
            _model.Settings = _model.Settings with { NextShortcut = shortcut };
        };

        _model.PropertyChanged += OnModelChanged;
        Refresh();
    }

    public void Detach() => _model.PropertyChanged -= OnModelChanged;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case null or "" or nameof(AppModel.Settings) or nameof(AppModel.NextChangeDate) or nameof(AppModel.IsPaused)
                or nameof(AppModel.LaunchAtLogin) or nameof(AppModel.ShortcutError):
                Refresh();
                break;
        }
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var settings = _model.Settings;

            // Launch at login: off and locked when the person turned it off in Windows (or policy did).
            var state = _model.LaunchAtLogin;
            LaunchToggle.IsOn = state == LaunchAtLoginState.Enabled;
            LaunchToggle.IsEnabled = state is LaunchAtLoginState.Enabled or LaunchAtLoginState.Disabled;
            LaunchRow.Help = state switch
            {
                LaunchAtLoginState.DisabledByUser => "Turned off in Windows Settings, so Salon can’t turn it back on.",
                LaunchAtLoginState.DisabledByPolicy => "Turned off by your organisation.",
                LaunchAtLoginState.Unavailable => "Only available when Salon is installed from its package.",
                _ => "",
            };
            StartupLink.Visibility = state == LaunchAtLoginState.DisabledByUser ? Visibility.Visible : Visibility.Collapsed;

            FrequencyBox.SelectedIndex = Array.IndexOf(Frequencies, settings.ChangeFrequency);
            FrequencyRow.Help = _model.IsPaused ? "Paused. The current painting stays until you pick another option." : "";

            TimeBox.SelectedTime = new TimeSpan(settings.ChangeTime.Hour, settings.ChangeTime.Minute, 0);
            TimeRow.IsEnabled = !_model.IsPaused;
            TimeRow.Opacity = _model.IsPaused ? 0.45 : 1;
            const string wake = "If your PC is asleep or off then, it changes when it wakes.";
            TimeRow.Help = _model.NextChangeDate is { } next ? $"Next change: {DateText.NextChange(next)}.\n{wake}" : wake;

            NotifyToggle.IsOn = settings.NotifyOnChange;

            if (!_recording) Recorder.Shortcut = settings.NextShortcut;
            var error = _model.ShortcutError;
            ShortcutErrorText.Text = error ?? "";
            ShortcutErrorText.Visibility = string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _updating = false;
        }
    }
}
