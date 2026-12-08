using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Salon.App.Model;
using Salon.App.Themes;
using Salon.App.Views.Components;
using Salon.Core.Storage;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace Salon.App.Views;

/// <summary>History and saved works (Swift's CollectionWindow): a gallery newest first, grouped by month,
/// with All / Saved, a search over title, artist and museum, and an inspector for the selected work.</summary>
public sealed partial class CollectionWindow : Window
{
    private readonly AppModel _model;
    private readonly List<CollectionTile> _tiles = [];
    private Dictionary<Guid, string?> _paths = [];
    private Guid? _selection;
    private int _pathGeneration;
    private bool _settingWallpaper;

    public CollectionWindow(AppModel model)
    {
        _model = model;
        InitializeComponent();
        Title = "Collection – Salon";
        WindowHelpers.SetIcon(this);
        WindowHelpers.ResizeAndCenter(this, 1100, 720);
        WindowHelpers.ColorTitleBar(this, Root);

        InspectorPlate.MaxWorkWidth = Tokens.Double("SalonInspectorWorkMaxWidth", 256);
        InspectorPlate.MaxWorkHeight = Tokens.Double("SalonInspectorWorkMaxHeight", 200);

        AllFilter.Checked += (_, _) => Rebuild(resetSelection: true);
        SavedFilter.Checked += (_, _) => Rebuild(resetSelection: true);
        SearchBox.TextChanged += (_, _) => Rebuild(resetSelection: false);
        SearchBox.QuerySubmitted += (_, _) => Rebuild(resetSelection: false);
        BrowseAllButton.Click += (_, _) =>
        {
            SearchBox.Text = "";
            AllFilter.IsChecked = true;
        };

        Gallery.ItemClick += (_, args) => { if (args.ClickedItem is CollectionTile tile) Select(tile.Entry.Id); };
        Gallery.DoubleTapped += (_, args) => { if (TileFrom(args.OriginalSource) is { } tile) Open(tile); };
        Gallery.ContextRequested += OnContextRequested;
        Gallery.ContainerContentChanging += OnContainerContentChanging;
        Gallery.KeyDown += OnGalleryKeyDown;

        SetWallpaperButton.Click += async (_, _) => { if (SelectedEntry is { } entry) await SetWallpaperAsync(entry); };
        KeepButton.Click += (_, _) => { if (SelectedEntry is { } entry) _model.ToggleKeep(entry); };

        Root.ActualThemeChanged += (_, _) =>
        {
            WindowHelpers.ColorTitleBar(this, Root);
            UpdateSelectionVisuals();
            UpdateInspector();
        };
        _model.PropertyChanged += OnModelChanged;
        _model.CacheCleared += OnCacheCleared;
        Closed += (_, _) =>
        {
            _model.PropertyChanged -= OnModelChanged;
            _model.CacheCleared -= OnCacheCleared;
        };

        ResolvePaths();
        Rebuild(resetSelection: true);
    }

    private HistoryEntry? SelectedEntry =>
        _selection is { } id ? _model.History.FirstOrDefault(e => e.Id == id) : null;

    private bool SavedOnly => SavedFilter.IsChecked == true;

    private string Query => SearchBox.Text?.Trim() ?? "";

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case null or "" or nameof(AppModel.History) or nameof(AppModel.KeptCount):
                ResolvePaths();
                Rebuild(resetSelection: false);
                break;
            case nameof(AppModel.Current) or nameof(AppModel.CacheCount):
                ResolvePaths();
                break;
        }
    }

    private void OnCacheCleared(object? sender, EventArgs e)
    {
        Thumbnails.Clear();
        ResolvePaths();
    }

    /// <summary>The cached file of every entry, looked up once off the UI thread (each lookup lists the cache
    /// folder), then applied to the tiles and the inspector.</summary>
    private async void ResolvePaths()
    {
        var generation = ++_pathGeneration;
        var history = _model.History.ToList();
        Dictionary<Guid, string?> paths;
        try
        {
            paths = await Task.Run(() => history.ToDictionary(entry => entry.Id, entry => _model.ImageFile(entry)));
        }
        catch (Exception)
        {
            return;
        }
        if (generation != _pathGeneration) return;
        _paths = paths;
        foreach (var tile in _tiles)
        {
            var path = PathOf(tile.Entry);
            if (path == tile.ImagePath && tile.ThumbnailRequested) continue;
            tile.ImagePath = path;
            tile.ThumbnailRequested = false;
            tile.Thumbnail = null;
            LoadThumbnail(tile);
        }
        UpdateInspector();
    }

    private string? PathOf(HistoryEntry entry) => _paths.TryGetValue(entry.Id, out var path) ? path : null;

    /// <summary>Filters, groups and shows the history; keeps the tiles (and the scroll position) when only
    /// the entries' Saved state changed.</summary>
    private void Rebuild(bool resetSelection)
    {
        var history = _model.History;
        AllCount.Text = history.Count.ToString(CultureInfo.CurrentCulture);
        SavedCount.Text = _model.KeptCount.ToString(CultureInfo.CurrentCulture);

        var query = Query;
        var visible = history.Reverse()
            .Where(e => !SavedOnly || e.IsKept)
            .Where(e => query.Length == 0 || Matches(e, query))
            .ToList();

        if (visible.Select(e => e.Id).SequenceEqual(_tiles.Select(t => t.Entry.Id)))
        {
            for (var i = 0; i < visible.Count; i++)
                if (!ReferenceEquals(_tiles[i].Entry, visible[i])) _tiles[i].Entry = visible[i];
        }
        else
        {
            _tiles.Clear();
            _tiles.AddRange(visible.Select(e => new CollectionTile(e) { ImagePath = PathOf(e) }));
            var months = _tiles
                .GroupBy(t => DateText.Month(t.Entry.ShownAt))
                .Select(g => new CollectionMonth(g.Key, g))
                .ToList();
            Gallery.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = months }.View;
        }

        if (resetSelection || _selection is null || visible.All(e => e.Id != _selection))
            _selection = visible.FirstOrDefault()?.Id;

        UpdateEmptyState(visible.Count == 0, query.Length > 0);
        UpdateSelectionVisuals();
        UpdateInspector();
    }

    private static bool Matches(HistoryEntry entry, string query) =>
        new[] { entry.Artwork.Title, entry.Artwork.Artist, entry.Artwork.Museum }
            .Any(s => s is not null && s.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    private void UpdateEmptyState(bool empty, bool searching)
    {
        Gallery.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyView.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (!empty) return;
        var culture = CultureInfo.CurrentCulture;
        EmptyCaption.Text = (searching ? "No matches" : SavedOnly ? "Saved · 0 works" : "Collection · 0 works").ToUpper(culture);
        EmptyTitle.Text = searching ? "Nothing by that name" : SavedOnly ? "Nothing saved yet" : "Nothing hung yet";
        EmptyMessage.Text = searching
            ? "Try a title, an artist or a museum."
            : SavedOnly
                ? "When a work stays with you, press Save on the card. It will hang here, and Salon can show it again whenever you like."
                : "Salon hangs a new work every day. Each one appears here, newest first.";
        BrowseAllButton.Visibility = SavedOnly && !searching ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Select(Guid id)
    {
        _selection = id;
        UpdateSelectionVisuals();
        UpdateInspector();
    }

    private void UpdateSelectionVisuals()
    {
        var ink3 = Tokens.ThemeBrush("SalonInk3Brush", Root);
        var none = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var tile in _tiles)
        {
            var selected = tile.Entry.Id == _selection;
            var accent = Accent.Brush(tile.Entry.Palette, Root);
            tile.OutlineBrush = selected ? accent : none;
            tile.KeptBrush = selected ? accent : ink3;
        }
    }

    private void UpdateInspector()
    {
        if (SelectedEntry is not { } entry || Gallery.Visibility != Visibility.Visible)
        {
            Inspector.Visibility = Visibility.Collapsed;
            return;
        }
        Inspector.Visibility = Visibility.Visible;
        InspectorPlate.Show(PathOf(entry));
        InspectorLabel.Show(entry, _model.Source(entry.Artwork.SourceId), DateText.Hung(entry.ShownAt), collapsible: false);

        if (entry.KeptAt is { } kept)
        {
            var accent = Accent.Brush(entry.Palette, Root);
            KeptLine.Visibility = Visibility.Visible;
            KeptText.Text = DateText.Kept(kept);
            KeptText.Foreground = accent;
            KeptIcon.Fill = accent;
        }
        else
        {
            KeptLine.Visibility = Visibility.Collapsed;
        }
        KeepButton.Content = entry.IsKept ? "Remove from Saved" : "Save";
        SetWallpaperButton.IsEnabled = !_settingWallpaper;
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is CollectionTile tile) LoadThumbnail(tile);
    }

    /// <summary>Loads a tile's thumbnail once, when its container is first realised.</summary>
    private async void LoadThumbnail(CollectionTile tile)
    {
        if (tile.ThumbnailRequested) return;
        tile.ThumbnailRequested = true;
        var path = tile.ImagePath;
        var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
        var image = await Thumbnails.LoadAsync(path, (int)Math.Ceiling(Tokens.Double("SalonTileWorkMax", 116) * Math.Max(scale, 1.0)));
        if (tile.ImagePath != path) return;
        tile.Thumbnail = image;
        tile.IsMissing = image is null;
    }

    private void OnGalleryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Space opens the selected work full size, as in File Explorer's preview.
        if (e.Key != VirtualKey.Space || _selection is not { } id) return;
        if (_tiles.FirstOrDefault(t => t.Entry.Id == id) is { } tile)
        {
            Open(tile);
            e.Handled = true;
        }
    }

    private static CollectionTile? TileFrom(object? source) =>
        source is FrameworkElement element ? element.DataContext as CollectionTile ?? (element as ContentControl)?.Content as CollectionTile : null;

    private void Open(CollectionTile tile) => Launch.OpenFile(PathOf(tile.Entry));

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (TileFrom(args.OriginalSource) is not { } tile || args.OriginalSource is not FrameworkElement target) return;
        args.Handled = true;
        Select(tile.Entry.Id);
        var entry = tile.Entry;
        var hasFile = PathOf(entry) is not null;

        var menu = new MenuFlyout();
        var open = new MenuFlyoutItem { Text = "Open", IsEnabled = hasFile };
        open.Click += (_, _) => Open(tile);
        var wallpaper = new MenuFlyoutItem { Text = "Set as Wallpaper" };
        wallpaper.Click += async (_, _) => await SetWallpaperAsync(entry);
        var saveAs = new MenuFlyoutItem { Text = "Save Image As…", IsEnabled = hasFile };
        saveAs.Click += async (_, _) => await SaveImageAsAsync(entry);
        var keep = new MenuFlyoutItem { Text = entry.IsKept ? "Remove from Saved" : "Save" };
        keep.Click += (_, _) => _model.ToggleKeep(entry);
        menu.Items.Add(open);
        menu.Items.Add(wallpaper);
        menu.Items.Add(saveAs);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(keep);

        if (args.TryGetPosition(target, out var point))
            menu.ShowAt(target, new FlyoutShowOptions { Position = point });
        else
            menu.ShowAt(target);
    }

    private async Task SetWallpaperAsync(HistoryEntry entry)
    {
        _settingWallpaper = true;
        SetWallpaperButton.IsEnabled = false;
        try { await _model.SetAsWallpaperAsync(entry); }
        catch (Exception) { }
        finally
        {
            _settingWallpaper = false;
            SetWallpaperButton.IsEnabled = true;
        }
    }

    /// <summary>Save Image As…: copies the cached original to a file the person picks.</summary>
    private async Task SaveImageAsAsync(HistoryEntry entry)
    {
        if (PathOf(entry) is not { } path || !File.Exists(path)) return;
        var name = _model.SuggestedFileName(entry);
        var extension = Path.GetExtension(name);
        if (string.IsNullOrEmpty(extension)) extension = Path.GetExtension(path);
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(name),
        };
        picker.FileTypeChoices.Add(extension.TrimStart('.').ToUpperInvariant() + " image", new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelpers.Handle(this));
        try
        {
            var target = await picker.PickSaveFileAsync();
            if (target is null) return;
            var source = await StorageFile.GetFileFromPathAsync(path);
            await source.CopyAndReplaceAsync(target);
        }
        catch (Exception) { }
    }
}
