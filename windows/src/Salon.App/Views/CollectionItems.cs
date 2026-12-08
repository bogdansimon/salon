using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Salon.Core.Storage;

namespace Salon.App.Views;

/// <summary>One tile in the Collection gallery.</summary>
public sealed partial class CollectionTile : INotifyPropertyChanged
{
    private HistoryEntry _entry;
    private ImageSource? _thumbnail;
    private Brush? _outlineBrush;
    private Brush? _keptBrush;
    private bool _missing;

    public CollectionTile(HistoryEntry entry) => _entry = entry;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The entry; replaced in place when only its Saved state changed.</summary>
    public HistoryEntry Entry
    {
        get => _entry;
        set
        {
            _entry = value;
            Raise(nameof(Entry));
            Raise(nameof(Title));
            Raise(nameof(Subtitle));
            Raise(nameof(KeptVisibility));
        }
    }

    /// <summary>The cached original, resolved off the UI thread when the gallery is built.</summary>
    public string? ImagePath { get; set; }

    /// <summary>True once a thumbnail load has started.</summary>
    public bool ThumbnailRequested { get; set; }

    public string Title => _entry.Artwork.Title;

    public string Subtitle => (_entry.Artwork.Artist ?? _entry.Artwork.Museum).ToUpper(CultureInfo.CurrentCulture);

    public Visibility KeptVisibility => _entry.IsKept ? Visibility.Visible : Visibility.Collapsed;

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; Raise(nameof(Thumbnail)); }
    }

    /// <summary>The stand-in frame when the image is no longer cached.</summary>
    public Visibility MissingVisibility => _missing ? Visibility.Visible : Visibility.Collapsed;

    public bool IsMissing
    {
        get => _missing;
        set { _missing = value; Raise(nameof(MissingVisibility)); }
    }

    /// <summary>The 2 px accent outline of the selected tile; transparent otherwise.</summary>
    public Brush? OutlineBrush
    {
        get => _outlineBrush;
        set { _outlineBrush = value; Raise(nameof(OutlineBrush)); }
    }

    /// <summary>The Saved bookmark: the accent when selected, ink3 otherwise.</summary>
    public Brush? KeptBrush
    {
        get => _keptBrush;
        set { _keptBrush = value; Raise(nameof(KeptBrush)); }
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A month of tiles: "November 2026 · 8 works".</summary>
public sealed partial class CollectionMonth : List<CollectionTile>
{
    public CollectionMonth(string title, IEnumerable<CollectionTile> tiles) : base(tiles) => Title = title;

    public string Title { get; }

    public string CountText => $"{Count} work{(Count == 1 ? "" : "s")}".ToUpper(CultureInfo.CurrentCulture);
}
