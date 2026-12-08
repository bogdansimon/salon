using Salon.Core.Models;
using SkiaSharp;

namespace Salon.Core.Storage;

/// <summary>Port of <c>ImageInspector</c> in <c>ImageCache.swift</c>. Decoding helpers live in other parts of this class.</summary>
public static partial class ImageInspector
{
    /// <summary>Pixel size from the file header, without decoding the image. EXIF orientations 5–8
    /// are rotated 90°, so width and height swap. Null when the file isn't a readable image.</summary>
    public static PixelSize? PixelSize(string path)
    {
        using var stream = File.Exists(path) ? File.OpenRead(path) : null;
        if (stream is null) return null;
        using var codec = SKCodec.Create(stream);
        if (codec is null) return null;
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0) return null;
        return IsRotated(codec.EncodedOrigin)
            ? new PixelSize(info.Height, info.Width)
            : new PixelSize(info.Width, info.Height);
    }

    /// <summary>EXIF orientations 5–8 (LeftTop, RightTop, RightBottom, LeftBottom).</summary>
    public static bool IsRotated(SKEncodedOrigin origin) => (int)origin >= 5;
}
