using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Salon.App.Model;
using Salon.App.Views.Components;
using Salon.Core.Storage;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Salon.App.Views.Settings;

/// <summary>Settings › Storage (Swift's StorageSettings).</summary>
public sealed partial class StoragePane : UserControl, ISettingsPane
{
    /// <summary>The Mac's limits, in MB.</summary>
    private static readonly int[] Limits = [512, 1024, 2048, 5120];

    private readonly AppModel _model;
    private readonly Func<IntPtr> _windowHandle;
    private readonly List<int> _limitValues = [];
    private bool _updating;

    public StoragePane(AppModel model, Func<IntPtr> windowHandle)
    {
        _model = model;
        _windowHandle = windowHandle;
        InitializeComponent();

        ShowCacheButton.Click += (_, _) => _model.ShowCacheInExplorer();
        ClearCacheButton.Click += async (_, _) =>
        {
            if (await ConfirmAsync("Clear the image cache?",
                    "Downloaded images are removed. Saved works and the current wallpaper stay.", "Clear Cache"))
            {
                _model.ClearCache();
                Thumbnails.Clear();
            }
        };
        ClearHistoryButton.Click += async (_, _) =>
        {
            var count = _model.History.Count;
            if (await ConfirmAsync("Clear all history?",
                    $"Salon will forget the {count} work{(count == 1 ? "" : "s")} it has shown. Saved works and the image cache stay, and works already shown still won’t repeat.",
                    "Clear History"))
                _model.ClearHistory();
        };
        LimitBox.SelectionChanged += (_, _) =>
        {
            if (_updating || LimitBox.SelectedIndex < 0) return;
            _model.Settings = _model.Settings with { CacheLimitMB = _limitValues[LimitBox.SelectedIndex] };
        };
        ExportButton.Click += async (_, _) => await ExportAsync();

        _model.PropertyChanged += OnModelChanged;
        Refresh();
    }

    public void Detach() => _model.PropertyChanged -= OnModelChanged;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case null or "" or nameof(AppModel.CacheBytes) or nameof(AppModel.CacheCount) or nameof(AppModel.Settings)
                or nameof(AppModel.History) or nameof(AppModel.HistoryStart) or nameof(AppModel.KeptCount):
                Refresh();
                break;
        }
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var culture = CultureInfo.CurrentCulture;
            CacheRow.Title = $"{ByteText.File(_model.CacheBytes)} · {_model.CacheCount.ToString(culture)} image{(_model.CacheCount == 1 ? "" : "s")}";

            var limit = _model.Settings.CacheLimitMB;
            var values = Limits.Contains(limit) ? Limits.ToList() : Limits.Append(limit).Order().ToList();
            if (!values.SequenceEqual(_limitValues))
            {
                _limitValues.Clear();
                _limitValues.AddRange(values);
                LimitBox.Items.Clear();
                foreach (var mb in values) LimitBox.Items.Add(ByteText.Megabytes(mb));
            }
            LimitBox.SelectedIndex = _limitValues.IndexOf(limit);

            var count = _model.History.Count;
            var works = $"{count.ToString(culture)} work{(count == 1 ? "" : "s")}";
            HistoryRow.Title = _model.HistoryStart is { } start ? $"{works} since {DateText.Long(start)}" : works;
            ClearHistoryButton.IsEnabled = count > 0;
            ExportButton.IsEnabled = _model.KeptCount > 0;
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>A confirmation with Cancel as the default; the destructive action never is.</summary>
    private async Task<bool> ConfirmAsync(string title, string message, string action)
    {
        if (XamlRoot is null) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = message,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActualTheme,
        };
        if (Application.Current.Resources.TryGetValue("DefaultContentDialogStyle", out var style) && style is Style s)
            dialog.Style = s;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            return false; // another dialog is already open
        }
    }

    private async Task ExportAsync()
    {
        var format = FormatBox.SelectedIndex == 1 ? FavoritesExporter.Format.Csv : FavoritesExporter.Format.Json;
        var extension = "." + format.RawValue();
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = "Salon saved works",
        };
        picker.FileTypeChoices.Add(format.DisplayName(), new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        try
        {
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await FileIO.WriteBytesAsync(file, _model.ExportKept(format));
            ExportErrorText.Visibility = Visibility.Collapsed;
        }
        catch (Exception error)
        {
            ExportErrorText.Text = $"Couldn’t export: {error.Message}";
            ExportErrorText.Visibility = Visibility.Visible;
        }
    }
}
