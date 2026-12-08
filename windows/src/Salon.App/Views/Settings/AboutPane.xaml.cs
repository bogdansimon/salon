using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Themes;
using Salon.App.Views.Components;

namespace Salon.App.Views.Settings;

/// <summary>Settings › About (Swift's AboutSettings).</summary>
public sealed partial class AboutPane : UserControl, ISettingsPane
{
    private const string Repository = "https://github.com/bogdansimon/salon";
    private readonly AppModel _model;

    public AboutPane(AppModel model)
    {
        _model = model;
        InitializeComponent();
        VersionText.Text = "Version " + Version();
        GitHubLink.Click += (_, _) => Launch.OpenUri(Repository);
        BuildCredits();
        ActualThemeChanged += (_, _) => BuildCredits();
    }

    public void Detach() { }

    private void BuildCredits()
    {
        CreditList.Children.Clear();
        var credits = _model.Sources.Select(s => (s.Info.Name, s.Info.Credit)).ToList();
        credits.Add(("Wikipedia", "Descriptions when a museum has none · CC BY-SA"));
        for (var i = 0; i < credits.Count; i++)
        {
            var row = new Grid
            {
                Padding = new Thickness(14, 8, 14, 8),
                ColumnSpacing = 16,
                BorderBrush = Tokens.ThemeBrush("SalonRuleBrush", this),
                BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0),
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var linkStyle = (Style)Application.Current.Resources["SalonLinkTextStyle"];
            row.Children.Add(new TextBlock { Text = credits[i].Item1, Style = linkStyle, Foreground = Tokens.ThemeBrush("SalonInkBrush", this) });
            var credit = new TextBlock
            {
                Text = credits[i].Item2,
                Style = linkStyle,
                Foreground = Tokens.ThemeBrush("SalonInk3Brush", this),
                TextAlignment = TextAlignment.Right,
            };
            Grid.SetColumn(credit, 1);
            row.Children.Add(credit);
            CreditList.Children.Add(row);
        }
    }

    /// <summary>"1.0.0 (412)": the package version when installed, else the assembly version.</summary>
    private static string Version()
    {
        try
        {
            var v = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build} ({v.Revision})";
        }
        catch (Exception)
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
            return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)} ({Math.Max(v.Revision, 0)})";
        }
    }
}
