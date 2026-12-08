using Salon.Core.Models;

namespace Salon.Core.Rendering;

/// <summary>A rectangle in pixels with a top-left origin. <see cref="WallpaperLayout.MatRect"/> returns whole
/// numbers (rounded half away from zero, like Swift's <c>.rounded()</c>) held as doubles, as Swift's <c>CGRect</c> does.</summary>
public readonly record struct PixelRect(double X, double Y, double Width, double Height)
{
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;
}

/// <summary>How a work meets the screen: cropped to fill it, or hung on a mat.</summary>
public enum Presentation { FullBleed, Mat }

/// <summary>Every tunable wallpaper number lives here. Values follow design/Mat.dc.html.
/// Port of <c>WallpaperLayout.swift</c>.</summary>
public static class WallpaperLayout
{
    // Full-bleed vs mat

    /// <summary>Max share of the artwork that "fill" may crop away before we switch to the mat.</summary>
    public const double FullBleedCropThreshold = 0.12;
    /// <summary>Max upscale allowed for full-bleed; beyond it the work goes on the mat
    /// ("never stretched past its source resolution", with a little tolerance).</summary>
    public const double MaxFullBleedUpscale = 1.15;

    // Mat geometry

    /// <summary>The work's width is also capped at this share of the screen width.</summary>
    public const double MaxWidthShare = 0.80;
    /// <summary>Bottom gap = 1.15 × top gap: hung slightly above centre, at eye line.</summary>
    public const double BottomToTopGapRatio = 1.15;

    // Mat shadow (points; scaled by the display's backing scale)

    /// <summary>One shadow layer, in points. <see cref="Blur"/> is CoreGraphics' blur; Skia's σ is blur / 2.</summary>
    public readonly record struct ShadowLayer(double OffsetY, double Blur, double Opacity);

    public static IReadOnlyList<ShadowLayer> Shadow { get; } =
    [
        new(OffsetY: 1, Blur: 2, Opacity: 0.24),
        new(OffsetY: 12, Blur: 32, Opacity: 0.20),
    ];

    // Decision

    /// <summary>Share of the artwork's area that aspect-fill would crop away on this display.</summary>
    public static double CropFraction(PixelSize image, PixelSize display)
    {
        double imageRatio = image.AspectRatio, displayRatio = display.AspectRatio;
        if (!(imageRatio > 0) || !(displayRatio > 0)) return 0;
        return 1 - Math.Min(imageRatio / displayRatio, displayRatio / imageRatio);
    }

    /// <summary>How much aspect-fill would have to enlarge the image to cover the display (infinity for an empty image).</summary>
    public static double FillScale(PixelSize image, PixelSize display)
    {
        if (image.Width <= 0 || image.Height <= 0) return double.PositiveInfinity;
        return Math.Max((double)display.Width / image.Width, (double)display.Height / image.Height);
    }

    public static Presentation Presentation(PixelSize image, PixelSize display, WorkFit fit)
    {
        if (fit == WorkFit.Whole) return Rendering.Presentation.Mat;
        if (fit == WorkFit.Auto && CropFraction(image, display) > FullBleedCropThreshold) return Rendering.Presentation.Mat;
        // Even "Fill screen" never shows a blurry, over-enlarged work.
        if (FillScale(image, display) > MaxFullBleedUpscale) return Rendering.Presentation.Mat;
        return Rendering.Presentation.FullBleed;
    }

    // Placement

    /// <summary>Where the work hangs on the mat, in pixels with a top-left origin.</summary>
    /// <param name="image">The work's pixel size.</param>
    /// <param name="canvas">The display in pixels.</param>
    /// <param name="topInset">Pixels taken by the menu bar / a top taskbar (excluded from the visible frame).</param>
    /// <param name="bottomInset">Pixels kept clear at the bottom (the Dock or taskbar, when the user asks for it).</param>
    /// <param name="margin">None / Small / Medium / Large.</param>
    public static PixelRect MatRect(PixelSize image, PixelSize canvas, double topInset, double bottomInset, MatMargin margin)
    {
        var visibleHeight = canvas.Height - topInset - bottomInset;
        var height = visibleHeight * margin.HeightShare();
        var width = height * image.AspectRatio;
        var maxWidth = canvas.Width * MaxWidthShare;
        if (width > maxWidth)
        {
            width = maxWidth;
            height = width / image.AspectRatio;
        }
        // Too-small sources: the margin grows instead of the image upscaling.
        if (width > image.Width)
        {
            width = image.Width;
            height = image.Height;
        }
        var gap = visibleHeight - height;
        var top = gap / (1 + BottomToTopGapRatio);
        return new PixelRect(Round((canvas.Width - width) / 2), Round(topInset + top), Round(width), Round(height));
    }

    /// <inheritdoc cref="MatRect(PixelSize, PixelSize, double, double, MatMargin)"/>
    public static PixelRect MatRect(PixelSize image, PixelSize canvas, double topInset, MatMargin margin) =>
        MatRect(image, canvas, topInset, 0, margin);

    /// <summary>Swift's <c>.rounded()</c>: half away from zero.</summary>
    private static double Round(double v) => Math.Round(v, MidpointRounding.AwayFromZero);
}
