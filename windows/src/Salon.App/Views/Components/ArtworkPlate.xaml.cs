using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Salon.App.Views.Components;

/// <summary>A work fitted inside <see cref="MaxWorkWidth"/> × <see cref="MaxWorkHeight"/>, opening full size
/// when clicked. Call <see cref="Show"/> with the cached original's path.</summary>
public sealed partial class ArtworkPlate : UserControl
{
    // The plate stays enabled without an image (a disabled button would dim the stand-in); a click then does nothing.
    private string? _path;
    private int _generation;

    public ArtworkPlate()
    {
        InitializeComponent();
        WorkShadow.Attach(ShadowHost, Work);
        PlateButton.Click += (_, _) => Launch.OpenFile(_path);
        PlateButton.PointerEntered += (_, _) => Badge.Visibility = _path is null ? Visibility.Collapsed : Visibility.Visible;
        PlateButton.PointerExited += (_, _) => Badge.Visibility = Visibility.Collapsed;
        PlateButton.PointerCanceled += (_, _) => Badge.Visibility = Visibility.Collapsed;
        ApplyMaxSize();
    }

    private double _maxWorkWidth = 300;
    private double _maxWorkHeight = 192;

    public double MaxWorkWidth
    {
        get => _maxWorkWidth;
        set { _maxWorkWidth = value; ApplyMaxSize(); }
    }

    public double MaxWorkHeight
    {
        get => _maxWorkHeight;
        set { _maxWorkHeight = value; ApplyMaxSize(); }
    }

    /// <summary>Shows the image at <paramref name="path"/> (null: not cached).</summary>
    public async void Show(string? path)
    {
        var generation = ++_generation;
        if (path == _path && Work.Source is not null) return;
        _path = path;
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        var pixels = (int)Math.Ceiling(Math.Max(MaxWorkWidth, MaxWorkHeight) * Math.Max(scale, 1.0));
        var image = await Thumbnails.LoadAsync(path, pixels);
        if (generation != _generation) return;
        Work.Source = image;
        WorkFrame.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        Missing.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        if (image is null) _path = null;
    }

    private void ApplyMaxSize()
    {
        if (Work is null) return;
        Work.MaxWidth = MaxWorkWidth;
        Work.MaxHeight = MaxWorkHeight;
        Missing.Width = MaxWorkHeight * 0.8;
        Missing.Height = MaxWorkHeight;
    }
}
