using SkiaSharp;

namespace Salon.Core.Storage;

public static partial class ImageInspector
{
    /// <summary>Decodes the image upright (EXIF orientation applied, like ImageIO's
    /// <c>kCGImageSourceCreateThumbnailWithTransform</c>), downsampling so the long side is at most
    /// <paramref name="maxPixelSize"/>. Never upsamples. Null when the file can't be decoded.
    /// Port of <c>ImageInspector.image(at:maxPixelSize:)</c> in <c>ImageCache.swift</c>.</summary>
    public static SKImage? Decode(string path, int maxPixelSize)
    {
        if (maxPixelSize <= 0 || !File.Exists(path)) return null;
        try
        {
            using var codec = SKCodec.Create(path);
            if (codec is null) return null;
            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0) return null;

            // Target size in the stored orientation (rotation doesn't change the long side).
            var longSide = Math.Max(info.Width, info.Height);
            int targetWidth = info.Width, targetHeight = info.Height;
            if (longSide > maxPixelSize)
            {
                var scale = (double)maxPixelSize / longSide;
                targetWidth = info.Width >= info.Height ? maxPixelSize : Math.Max(1, (int)Math.Round(info.Width * scale, MidpointRounding.AwayFromZero));
                targetHeight = info.Height > info.Width ? maxPixelSize : Math.Max(1, (int)Math.Round(info.Height * scale, MidpointRounding.AwayFromZero));
            }

            using var decoded = DecodeScaled(codec, targetWidth, targetHeight);
            if (decoded is null) return null;
            using var resized = Downsample(decoded, targetWidth, targetHeight);
            using var upright = Orient(resized ?? decoded, codec.EncodedOrigin);
            var result = upright ?? resized ?? decoded;
            return SKImage.FromBitmap(result); // copies the pixels: the bitmaps are disposed here
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Decodes at the smallest size the codec supports natively (JPEG: 1/8 steps) that is still at
    /// least the target, so large JPEGs decode fast; otherwise at full size. sRGB, 8-bit.</summary>
    private static SKBitmap? DecodeScaled(SKCodec codec, int targetWidth, int targetHeight)
    {
        var info = codec.Info;
        var size = new SKSizeI(info.Width, info.Height);
        if (targetWidth < info.Width || targetHeight < info.Height)
        {
            var scaled = codec.GetScaledDimensions((float)Math.Max((double)targetWidth / info.Width, (double)targetHeight / info.Height));
            if (scaled.Width >= targetWidth && scaled.Height >= targetHeight && scaled.Width <= info.Width && scaled.Height <= info.Height)
                size = scaled;
        }
        var alpha = info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        var decodeInfo = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, alpha, SKColorSpace.CreateSrgb());
        var bitmap = new SKBitmap(decodeInfo);
        var result = codec.GetPixels(decodeInfo, bitmap.GetPixels());
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bitmap;
        if (size.Width != info.Width || size.Height != info.Height)
        {
            // Scaled decoding refused: fall back to full size.
            bitmap.Dispose();
            decodeInfo = decodeInfo.WithSize(info.Width, info.Height);
            bitmap = new SKBitmap(decodeInfo);
            result = codec.GetPixels(decodeInfo, bitmap.GetPixels());
            if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bitmap;
        }
        bitmap.Dispose();
        return null;
    }

    /// <summary>High-quality resize to the target: halving steps (bilinear) while more than 2× too big,
    /// then one Mitchell cubic pass. Null when the bitmap is already the target size.</summary>
    private static SKBitmap? Downsample(SKBitmap source, int targetWidth, int targetHeight)
    {
        if (source.Width == targetWidth && source.Height == targetHeight) return null;
        var current = source;
        while (current.Width >= targetWidth * 2 && current.Height >= targetHeight * 2)
        {
            var half = current.Resize(current.Info.WithSize(Math.Max(targetWidth, current.Width / 2), Math.Max(targetHeight, current.Height / 2)),
                                      new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            if (!ReferenceEquals(current, source)) current.Dispose();
            if (half is null) return null;
            current = half;
        }
        if (current.Width == targetWidth && current.Height == targetHeight) return current;
        var final = current.Resize(current.Info.WithSize(targetWidth, targetHeight), new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (!ReferenceEquals(current, source)) current.Dispose();
        return final;
    }

    /// <summary>Applies an EXIF orientation so the bitmap is upright. Null for <see cref="SKEncodedOrigin.TopLeft"/>.</summary>
    internal static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft || (int)origin < 1 || (int)origin > 8) return null;
        float w = source.Width, h = source.Height;
        // Maps stored coordinates (x, y) to upright ones: x' = ScaleX·x + SkewX·y + TransX, y' = SkewY·x + ScaleY·y + TransY.
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),     // 2: mirror horizontally
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1), // 3: rotate 180°
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),   // 4: mirror vertically
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),       // 5: transpose
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),     // 6: rotate 90° clockwise
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1), // 7: transverse
            _ => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),                            // 8: rotate 90° counter-clockwise
        };
        var rotated = IsRotated(origin);
        var info = source.Info.WithSize(rotated ? source.Height : source.Width, rotated ? source.Width : source.Height);
        var output = new SKBitmap(info);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        return output;
    }
}
