using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Views.Components;
using Salon.App.Views.Settings;

namespace Salon.App.Views;

/// <summary>The Settings window (Swift's SettingsView): a NavigationView with one pane per section.
/// Panes are created on first visit and kept while the window is open.</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly AppModel _model;
    private readonly Dictionary<string, UIElement> _panes = new(StringComparer.Ordinal);

    public SettingsWindow(AppModel model)
    {
        _model = model;
        InitializeComponent();
        Title = "Salon Settings";
        WindowHelpers.SetIcon(this);
        WindowHelpers.ResizeAndCenter(this, 860, 720);
        WindowHelpers.ColorTitleBar(this, Root);
        Root.ActualThemeChanged += (_, _) => WindowHelpers.ColorTitleBar(this, Root);

        Navigation.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem is NavigationViewItem { Tag: string tag }) Show(tag);
        };
        Closed += (_, _) =>
        {
            foreach (var pane in _panes.Values.OfType<ISettingsPane>()) pane.Detach();
        };

        ShowPane("general");
    }

    /// <summary>Selects a pane: "general", "artwork", "sources", "storage" or "about".</summary>
    public void ShowPane(string tag)
    {
        var item = Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag as string == tag)
                   ?? Navigation.MenuItems.OfType<NavigationViewItem>().First();
        if (ReferenceEquals(Navigation.SelectedItem, item)) Show((string)item.Tag);
        else Navigation.SelectedItem = item;
    }

    private void Show(string tag)
    {
        if (!_panes.TryGetValue(tag, out var pane))
        {
            pane = tag switch
            {
                "artwork" => new ArtworkPane(_model),
                "sources" => new SourcesPane(_model),
                "storage" => new StoragePane(_model, () => WindowHelpers.Handle(this)),
                "about" => new AboutPane(_model),
                _ => new GeneralPane(_model),
            };
            _panes[tag] = pane;
        }
        PaneHost.Content = pane;
        PaneScroll.ChangeView(null, 0, null, true);
        Navigation.Header = null;
    }
}
