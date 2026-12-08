using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Salon.App.Model;
using Salon.App.Themes;
using Salon.App.Views.Components;
using Salon.Core.Models;
using Salon.Core.Rendering;

namespace Salon.App.Views.Settings;

/// <summary>Settings › Artwork (Swift's ArtworkSettings and MatPreview). "Keep clear of the menu bar" is
/// not shown on Windows; with Show = Fill screen the mat options don't apply and are hidden.</summary>
public sealed partial class ArtworkPane : UserControl, ISettingsPane
{
    /// <summary>The preview is a 16:10 monitor at 480 × 300.</summary>
    private const int PreviewWidth = 480;
    private const int PreviewHeight = 300;

    private readonly AppModel _model;
    private readonly DispatcherQueueTimer _previewTimer;
    private readonly DispatcherQueueTimer _colorTimer;
    private bool _updating;
    private string _previewKey = "";
    private int _previewGeneration;

    public ArtworkPane(AppModel model)
    {
        _model = model;
        InitializeComponent();

        _previewTimer = DispatcherQueue.CreateTimer();
        _previewTimer.Interval = TimeSpan.FromMilliseconds(250);
        _previewTimer.IsRepeating = false;
        _previewTimer.Tick += (_, _) => RenderPreview();
        _colorTimer = DispatcherQueue.CreateTimer();
        _colorTimer.Interval = TimeSpan.FromMilliseconds(150);
        _colorTimer.IsRepeating = false;
        _colorTimer.Tick += (_, _) => CommitColor();

        foreach (var (box, type) in new[] { (PaintingsBox, ObjectType.Painting), (PrintsBox, ObjectType.Print), (DrawingsBox, ObjectType.Drawing) })
        {
            box.Checked += (_, _) => SetType(type, true);
            box.Unchecked += (_, _) => SetType(type, false);
        }
        HighlightsToggle.Toggled += (_, _) => Change(s => s with { HighlightsOnly = HighlightsToggle.IsOn });

        FitWhole.Checked += (_, _) => Change(s => s with { WorkFit = WorkFit.Whole });
        FitAuto.Checked += (_, _) => Change(s => s with { WorkFit = WorkFit.Auto });
        FitFill.Checked += (_, _) => Change(s => s with { WorkFit = WorkFit.Fill });

        MatAuto.Checked += (_, _) => Change(s => s with { MatStyle = MatStyle.Auto });
        MatNeutral.Checked += (_, _) => Change(s => s with { MatStyle = MatStyle.Neutral });
        MatCustom.Checked += (_, _) => Change(s => s.MatStyle.Kind == MatStyleKind.Custom ? s : s with { MatStyle = MatStyle.Custom(PaletteRules.NeutralLight) });
        MatColorPicker.ColorChanged += (_, _) =>
        {
            if (_updating) return;
            _colorTimer.Stop();
            _colorTimer.Start();
        };

        MarginNone.Checked += (_, _) => Change(s => s with { MatMargin = MatMargin.Flush });
        MarginSmall.Checked += (_, _) => Change(s => s with { MatMargin = MatMargin.Small });
        MarginMedium.Checked += (_, _) => Change(s => s with { MatMargin = MatMargin.Medium });
        MarginLarge.Checked += (_, _) => Change(s => s with { MatMargin = MatMargin.Large });

        AvoidTaskbarToggle.Toggled += (_, _) => Change(s => s with { AvoidDock = AvoidTaskbarToggle.IsOn });

        ActualThemeChanged += (_, _) => SchedulePreview();
        _model.PropertyChanged += OnModelChanged;
        Refresh();
    }

    public void Detach()
    {
        _model.PropertyChanged -= OnModelChanged;
        _previewTimer.Stop();
        _colorTimer.Stop();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case null or "" or nameof(AppModel.Settings) or nameof(AppModel.Current) or nameof(AppModel.IsDarkTheme):
                Refresh();
                break;
        }
    }

    private void Change(Func<Salon.Core.Storage.AppSettings, Salon.Core.Storage.AppSettings> change)
    {
        if (_updating) return;
        var next = change(_model.Settings);
        if (!next.Equals(_model.Settings)) _model.Settings = next;
    }

    /// <summary>At least one object type stays selected.</summary>
    private void SetType(ObjectType type, bool on)
    {
        if (_updating) return;
        var types = new HashSet<ObjectType>(_model.Settings.ObjectTypes);
        if (on) types.Add(type); else types.Remove(type);
        if (types.Count == 0)
        {
            Refresh(); // put the last box back
            return;
        }
        _model.Settings = _model.Settings with { ObjectTypes = types };
    }

    private void CommitColor()
    {
        var color = Accent.ToSRGB(MatColorPicker.Color);
        Change(s => s with { MatStyle = MatStyle.Custom(color) });
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var s = _model.Settings;
            PaintingsBox.IsChecked = s.ObjectTypes.Contains(ObjectType.Painting);
            PrintsBox.IsChecked = s.ObjectTypes.Contains(ObjectType.Print);
            DrawingsBox.IsChecked = s.ObjectTypes.Contains(ObjectType.Drawing);
            HighlightsToggle.IsOn = s.HighlightsOnly;

            FitWhole.IsChecked = s.WorkFit == WorkFit.Whole;
            FitAuto.IsChecked = s.WorkFit == WorkFit.Auto;
            FitFill.IsChecked = s.WorkFit == WorkFit.Fill;
            FitRow.Help = s.WorkFit switch
            {
                WorkFit.Whole => "The whole work on a background, never cropped.",
                WorkFit.Auto => "Fills the screen when that crops 12% or less; otherwise the whole work on a background.",
                _ => "Fills the screen, cropping the edges. A work too small to fill it sharply goes on the default background.",
            };
            MatOptions.Visibility = s.WorkFit == WorkFit.Fill ? Visibility.Collapsed : Visibility.Visible;

            MatAuto.IsChecked = s.MatStyle.Kind == MatStyleKind.Auto;
            MatNeutral.IsChecked = s.MatStyle.Kind == MatStyleKind.Neutral;
            MatCustom.IsChecked = s.MatStyle.Kind == MatStyleKind.Custom;
            var custom = s.MatStyle.Kind == MatStyleKind.Custom ? s.MatStyle.Color : PaletteRules.NeutralLight;
            ColorButton.Visibility = s.MatStyle.Kind == MatStyleKind.Custom ? Visibility.Visible : Visibility.Collapsed;
            ColorSwatch.Background = new SolidColorBrush(Accent.ToColor(custom));
            if (!_colorTimer.IsRunning) MatColorPicker.Color = Accent.ToColor(custom);
            const string what = "The area around the painting. ";
            MatRow.Help = what + s.MatStyle.Kind switch
            {
                MatStyleKind.Auto => "A quiet tone picked from the painting’s edges: dark for dark works, light for light ones.",
                MatStyleKind.Neutral => "Dark grey in dark mode, warm off-white in light mode.",
                _ => "One colour of your choice for every work.",
            };

            MarginNone.IsChecked = s.MatMargin == MatMargin.Flush;
            MarginSmall.IsChecked = s.MatMargin == MatMargin.Small;
            MarginMedium.IsChecked = s.MatMargin == MatMargin.Medium;
            MarginLarge.IsChecked = s.MatMargin == MatMargin.Large;
            AvoidTaskbarToggle.IsOn = s.AvoidDock;

            PreviewCaption.Text = _model.Current is { } entry
                ? $"Preview · {entry.Artwork.Title}".ToUpper(CultureInfo.CurrentCulture)
                : "";
        }
        finally
        {
            _updating = false;
        }
        SchedulePreview();
    }

    /// <summary>Re-renders the preview, debounced, when anything it depends on changed.</summary>
    private void SchedulePreview()
    {
        var s = _model.Settings;
        var key = string.Join("|", _model.Current?.Id, s.MatStyle, s.MatMargin, s.AvoidDock, s.AvoidMenuBar, s.WorkFit,
            _model.IsDarkTheme, ActualTheme);
        if (key == _previewKey) return;
        _previewKey = key;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private async void RenderPreview()
    {
        var generation = ++_previewGeneration;
        byte[]? png;
        try { png = await _model.RenderPreviewPngAsync(PreviewWidth, PreviewHeight); }
        catch (Exception) { png = null; }
        if (generation != _previewGeneration) return;
        if (png is null)
        {
            PreviewImage.Source = null;
            return;
        }
        try
        {
            var image = await Thumbnails.FromPngAsync(png);
            if (generation == _previewGeneration) PreviewImage.Source = image;
        }
        catch (Exception) { }
    }
}
