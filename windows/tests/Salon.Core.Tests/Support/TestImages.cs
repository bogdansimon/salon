using SkiaSharp;

namespace Salon.Core.Tests.Support;

/// <summary>Port of <c>TestImages.swift</c>.</summary>
public static class TestImages
{
    public static SKBitmap Solid(int width, int height, SKColor color)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(color);
        return bitmap;
    }

    /// <summary>A small-file JPEG of the given pixel size (solid colour compresses to almost nothing).</summary>
    public static byte[] JpegData(int width, int height)
    {
        using var bitmap = Solid(width, height, new SKColor(128, 115, 77));
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 30);
        return data.ToArray();
    }
}
