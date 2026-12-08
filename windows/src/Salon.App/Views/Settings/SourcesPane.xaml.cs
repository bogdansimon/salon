using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Views.Components;
using Salon.Core.Sources;

namespace Salon.App.Views.Settings;

/// <summary>Settings › Sources (Swift's SourcesSettings): which collections Salon picks from. Health is still
/// tracked internally (a failing source is skipped for a while) but not shown.</summary>
public sealed partial class SourcesPane : UserControl, ISettingsPane
{
    private readonly AppModel _model;
    private readonly Dictionary<SourceId, ToggleSwitch> _switches = [];
    private bool _updating;

    public SourcesPane(AppModel model)
    {
        _model = model;
        InitializeComponent();
        BuildRows();
        // The rows are built in code with the theme's brushes; build them again when it changes.
        ActualThemeChanged += (_, _) =>
        {
            SourceList.Children.Clear();
            _switches.Clear();
            BuildRows();
            Refresh();
        };
        _model.PropertyChanged += OnModelChanged;
        Refresh();
    }

    public void Detach() => _model.PropertyChanged -= OnModelChanged;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(AppModel.Settings) or nameof(AppModel.Sources)) Refresh();
    }

    private void BuildRows()
    {
        var first = true;
        foreach (var source in _model.Sources)
        {
            var row = new Grid
            {
                Padding = new Thickness(14, 9, 14, 9),
                MinHeight = 44,
                ColumnSpacing = 16,
                BorderBrush = Themes.Tokens.ThemeBrush("SalonRuleBrush", this),
                BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            first = false;

            var label = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock { Text = source.Info.Name, Style = TextStyle("SalonBodyTextStyle") });
            var host = Launch.DisplayHost(source.Info.Website);
            var link = new HyperlinkButton
            {
                Content = host + " ↗",
                FontSize = 11.5,
                Foreground = Themes.Tokens.ThemeBrush("SalonInk3Brush", this),
                Style = (Style)Application.Current.Resources["SalonLinkButtonStyle"],
            };
            var website = source.Info.Website;
            link.Click += (_, _) => Launch.OpenUri(website);
            ToolTipService.SetToolTip(link, $"Open {host} in your browser");
            label.Children.Add(link);

            // A key field only for sources that need one (none today).
            if (source.Info.RequiresApiKey) label.Children.Add(KeyField(source));
            row.Children.Add(label);

            var toggle = new ToggleSwitch
            {
                OnContent = "",
                OffContent = "",
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(toggle, $"Use {source.Info.Name}");
            var id = source.Id;
            toggle.Toggled += (_, _) => SetEnabled(id, toggle.IsOn);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            _switches[id] = toggle;

            SourceList.Children.Add(row);
        }
    }

    private StackPanel KeyField(IArtSource source)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var box = new PasswordBox { Width = 220, PlaceholderText = "Paste a new key", Password = _model.ApiKey(source.Id) ?? "" };
        AutomationProperties.SetName(box, $"{source.Info.Name} API key");
        var save = new Button { Content = "Save" };
        var id = source.Id;
        save.Click += (_, _) => _model.SetApiKey(string.IsNullOrWhiteSpace(box.Password) ? null : box.Password.Trim(), id);
        line.Children.Add(box);
        line.Children.Add(save);
        panel.Children.Add(line);
        var help = source.Info.ApiKeyHelp is { } h ? h + " Stored in Windows Credential Manager." : "Stored in Windows Credential Manager.";
        panel.Children.Add(new TextBlock { Text = help, Style = TextStyle("SalonHelpTextStyle") });
        return panel;
    }

    private void SetEnabled(SourceId id, bool on)
    {
        if (_updating) return;
        var map = new Dictionary<SourceId, bool>(_model.Settings.SourceEnabled) { [id] = on };
        _model.Settings = _model.Settings with { SourceEnabled = map };
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var settings = _model.Settings;
            var enabled = _model.Sources.Where(settings.IsEnabled).ToList();
            foreach (var source in _model.Sources)
            {
                if (!_switches.TryGetValue(source.Id, out var toggle)) continue;
                var on = settings.IsEnabled(source);
                toggle.IsOn = on;
                // At least one collection stays on, or there is nothing to hang.
                toggle.IsEnabled = !(on && enabled.Count == 1);
            }
            EnabledCount.Text = $"{enabled.Count} of {_model.Sources.Count} on".ToUpper(CultureInfo.CurrentCulture);
        }
        finally
        {
            _updating = false;
        }
    }

    private static Style TextStyle(string key) => (Style)Application.Current.Resources[key];
}
