using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Salon.Core.Storage;
using SkiaSharp;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Salon.App.Views.Components;

/// <summary>Downsampled copies of cached originals for the card, the inspector and the tiles, with a small
/// in-memory cache keyed by path and size. Decoding goes through WIC (BitmapImage with a decode size);
/// formats it can't read fall back to SkiaSharp, which Salon.Core already uses.</summary>
public static class Thumbnails
{
    private const int Capacity = 160;
    private static readonly Dictionary<string, LinkedListNode<(string Key, ImageSource Image)>> Index = new(StringComparer.Ordinal);
    private static readonly LinkedList<(string Key, ImageSource Image)> Recent = new();

    /// <summary>The image at <paramref name="path"/> with its long side at most <paramref name="maxPixelSize"/>
    /// physical pixels, or null when the file is missing or unreadable. Call on the UI thread.</summary>
    public static async Task<ImageSource?> LoadAsync(string? path, int maxPixelSize)
    {
        if (string.IsNullOrEmpty(path) || maxPixelSize <= 0) return null;
        var key = $"{path}|{maxPixelSize}";
        if (Index.TryGetValue(key, out var hit))
        {
            Recent.Remove(hit);
            Recent.AddFirst(hit);
            return hit.Value.Image;
        }
        if (!File.Exists(path)) return null;

        var image = await DecodeAsync(path, maxPixelSize);
        if (image is null) return null;

        if (Index.TryGetValue(key, out var raced)) return raced.Value.Image;
        var node = Recent.AddFirst((key, image));
        Index[key] = node;
        while (Recent.Count > Capacity && Recent.Last is { } last)
        {
            Recent.RemoveLast();
            Index.Remove(last.Value.Key);
        }
        return image;
    }

    /// <summary>Forgets every cached copy (after Clear Cache).</summary>
    public static void Clear()
    {
        Index.Clear();
        Recent.Clear();
    }

    private static async Task<ImageSource?> DecodeAsync(string path, int maxPixelSize)
    {
        try
        {
            var size = await Task.Run(() => ImageInspector.PixelSize(path));
            var bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Physical };
            if (size is { } s)
            {
                // Fit the long side; never ask for more than the original has.
                if (s.Width >= s.Height) bitmap.DecodePixelWidth = Math.Min(maxPixelSize, s.Width);
                else bitmap.DecodePixelHeight = Math.Min(maxPixelSize, s.Height);
            }
            else
            {
                bitmap.DecodePixelWidth = maxPixelSize;
            }
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception)
        {
            return await DecodeWithSkiaAsync(path, maxPixelSize);
        }
    }

    private static async Task<ImageSource?> DecodeWithSkiaAsync(string path, int maxPixelSize)
    {
        try
        {
            var png = await Task.Run(() =>
            {
                using var image = ImageInspector.Decode(path, maxPixelSize);
                using var data = image?.Encode(SKEncodedImageFormat.Png, 100);
                return data?.ToArray();
            });
            if (png is null) return null;
            return await FromPngAsync(png);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Encoded image bytes (PNG, JPEG) as an image source.</summary>
    public static async Task<BitmapImage> FromPngAsync(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
}
