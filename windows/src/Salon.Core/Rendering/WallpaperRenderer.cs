using Salon.Core.Models;
using SkiaSharp;

namespace Salon.Core.Rendering;

/// <summary>Draws the final wallpaper for one display: the artwork full-bleed, or hung on
/// a mat. Nothing else is ever drawn: no text, no logo. Port of <c>WallpaperRenderer.swift</c>.</summary>
public static class WallpaperRenderer
{
    /// <param name="Size">Native pixel size.</param>
    /// <param name="TopInset">Pixels taken at the top (menu bar / a top taskbar), excluded from the mat's visible frame.</param>
    /// <param name="BottomInset">Taskbar/Dock height in pixels, when the work should stay clear of it; otherwise 0.</param>
    /// <param name="BackingScale">Points → pixels (DPI / 96 on Windows), for scaling the shadow.</param>
    public sealed record Display(PixelSize Size, double TopInset, double BottomInset, double BackingScale)
    {
        public Display(PixelSize size, double topInset, double backingScale) : this(size, topInset, 0, backingScale) { }
    }

    public sealed record Options(WorkFit Fit, MatMargin Margin, SRGBColor MatColor);

    /// <summary>Cubic (Mitchell) sampling: the equivalent of CoreGraphics' high interpolation quality.</summary>
    internal static SKSamplingOptions HighQuality { get; } = new(SKCubicResampler.Mitchell);

    /// <summary>The wallpaper at exactly the display's pixel size, opaque, in sRGB. Null if the canvas can't be made.</summary>
    public static SKImage? Render(SKImage image, Display display, Options options)
    {
        var canvasSize = display.Size;
        if (canvasSize.Width <= 0 || canvasSize.Height <= 0) return null;
        var imageSize = new PixelSize(image.Width, image.Height);
        var info = new SKImageInfo(canvasSize.Width, canvasSize.Height, SKColorType.Rgba8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb());
        using var surface = SKSurface.Create(info);
        if (surface is null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);
        var bounds = SKRect.Create(0, 0, canvasSize.Width, canvasSize.Height);

        switch (WallpaperLayout.Presentation(imageSize, canvasSize, options.Fit))
        {
            case Presentation.FullBleed:
            {
                var scale = WallpaperLayout.FillScale(imageSize, canvasSize);
                var width = image.Width * scale;
                var height = image.Height * scale;
                var rect = SKRect.Create((float)((bounds.Width - width) / 2), (float)((bounds.Height - height) / 2), (float)width, (float)height);
                using var paint = new SKPaint { IsAntialias = true };
                canvas.DrawImage(image, rect, HighQuality, paint);
                break;
            }
            case Presentation.Mat:
            {
                var mat = ToSKColor(options.MatColor);
                canvas.Clear(mat);
                var r = WallpaperLayout.MatRect(imageSize, canvasSize, display.TopInset, display.BottomInset, options.Margin);
                var rect = SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
                foreach (var layer in WallpaperLayout.Shadow)
                {
                    // CoreGraphics' blur ≈ a Gaussian σ of blur / 2. Skia's origin is top-left, so +y is down.
                    var sigma = (float)(layer.Blur * display.BackingScale / 2);
                    var shadowColor = SKColors.Black.WithAlpha((byte)Math.Round(layer.Opacity * 255, MidpointRounding.AwayFromZero));
                    using var filter = SKImageFilter.CreateDropShadow(0, (float)(layer.OffsetY * display.BackingScale), sigma, sigma, shadowColor);
                    using var paint = new SKPaint { Color = mat, ImageFilter = filter, IsAntialias = true };
                    canvas.DrawRect(rect, paint);
                }
                using (var paint = new SKPaint { IsAntialias = true })
                    canvas.DrawImage(image, rect, HighQuality, paint);
                break;
            }
        }
        canvas.Flush();
        return surface.Snapshot();
    }

    /// <inheritdoc cref="Render(SKImage, Display, Options)"/>
    public static SKImage? Render(SKBitmap bitmap, Display display, Options options)
    {
        using var image = SKImage.FromBitmap(bitmap);
        return image is null ? null : Render(image, display, options);
    }

    /// <summary>Writes <paramref name="image"/> as a JPEG (quality 0…1, default 0.92).</summary>
    /// <exception cref="IOException">When encoding or writing fails.</exception>
    public static void WriteJpeg(SKImage image, string path, double quality = 0.92)
    {
        var q = (int)Math.Round(Math.Clamp(quality, 0, 1) * 100, MidpointRounding.AwayFromZero);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, q) ?? throw new IOException($"Couldn't encode a JPEG for {path}.");
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    /// <summary>The colour as 8-bit sRGB, rounded like <see cref="SRGBColor.HexString"/>.</summary>
    public static SKColor ToSKColor(SRGBColor color) =>
        new((byte)SRGBColor.Byte(color.Red), (byte)SRGBColor.Byte(color.Green), (byte)SRGBColor.Byte(color.Blue));
}
