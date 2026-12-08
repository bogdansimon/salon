using SkiaSharp;

namespace Salon.Core.Rendering;

/// <summary>Colours derived from a painting: the auto mat and the UI accent.
/// Rules from design/Mat.dc.html (mat) and design/Tokens.dc.html (accent). Port of <c>PaletteRules</c> in <c>Palette.swift</c>.</summary>
public static class PaletteRules
{
    // Mat (Auto)
    internal const double EdgeBand = 0.04;
    internal const double MatChromaFactor = 0.35;
    internal const double MatMaxChroma = 0.035;
    internal const double DarkPaintingL = 0.45;
    internal static readonly (double Lower, double Upper) DeepMatL = (0.24, 0.30);
    internal static readonly (double Lower, double Upper) LightMatL = (0.88, 0.92);
    // Accent
    internal const int AccentClusters = 5;
    internal const double GreyChroma = 0.03;
    internal const double AccentLightL = 0.45;
    internal const double AccentDarkL = 0.78;
    internal const double AccentMaxChroma = 0.08;

    // Fixed neutral mat
    public static SRGBColor NeutralDark { get; } = SRGBColor.Hex("#2B2825");
    public static SRGBColor NeutralLight { get; } = SRGBColor.Hex("#E9E4DA");

    /// <summary>The mat colour for <paramref name="style"/>, given the painting's edge colour and the system appearance.</summary>
    public static SRGBColor MatColor(MatStyle style, SRGBColor edge, bool darkAppearance) => style.Kind switch
    {
        MatStyleKind.Custom => style.Color,
        MatStyleKind.Neutral => darkAppearance ? NeutralDark : NeutralLight,
        _ => AutoMat(edge),
    };

    /// <summary>Keep the edge hue, cut chroma, go deep for dark paintings and light otherwise,
    /// picking the end of the range farthest from the edge so the border still reads.</summary>
    public static SRGBColor AutoMat(SRGBColor edge)
    {
        var lch = edge.Oklch;
        var range = lch.L < DarkPaintingL ? DeepMatL : LightMatL;
        var mid = (range.Lower + range.Upper) / 2;
        var l = lch.L < mid ? range.Upper : range.Lower;
        var c = Math.Min(lch.C * MatChromaFactor, MatMaxChroma);
        return new OKLCH(l, c, lch.H).Rgb;
    }

    /// <summary>Most common chromatic mid-tone (k-means over the pixels, near-greys skipped),
    /// fixed to the accent lightness for each appearance. Null when fewer than 5 chromatic samples.</summary>
    public static (SRGBColor Light, SRGBColor Dark)? Accent(IReadOnlyList<SRGBColor> pixels)
    {
        var samples = pixels.Select(p => p.Oklab).Where(s => s.Lch.C >= GreyChroma && s.L >= 0.2 && s.L <= 0.9).ToList();
        if (samples.Count < AccentClusters) return null;
        if (KMeans.DominantCenter(samples, AccentClusters) is not { } dominant) return null;
        var lch = dominant.Lch;
        var c = Math.Min(lch.C, AccentMaxChroma);
        return (new OKLCH(AccentLightL, c, lch.H).Rgb, new OKLCH(AccentDarkL, c, lch.H).Rgb);
    }

    /// <summary>Average colour (in OKLab) of the 4% band around the image's edges.
    /// <paramref name="pixels"/> are row-major, <paramref name="width"/> × <paramref name="height"/>.</summary>
    public static SRGBColor EdgeColor(IReadOnlyList<SRGBColor> pixels, int width, int height)
    {
        var band = Math.Max(1, (int)Math.Round(Math.Min(width, height) * EdgeBand, MidpointRounding.AwayFromZero));
        double sumL = 0, sumA = 0, sumB = 0, count = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (!(x < band || y < band || x >= width - band || y >= height - band)) continue;
                var lab = pixels[y * width + x].Oklab;
                sumL += lab.L; sumA += lab.A; sumB += lab.B; count += 1;
            }
        }
        if (count <= 0) return ArtworkPalette.Fallback.Edge;
        return new OKLab(sumL / count, sumA / count, sumB / count).Rgb;
    }

    /// <summary>Edge colour and accent for a decoded image (downsampled to keep this fast).</summary>
    public static ArtworkPalette Palette(SKImage image)
    {
        if (Bitmap.Pixels(image, 64) is not { } sampled) return ArtworkPalette.Fallback;
        var edge = EdgeColor(sampled.Pixels, sampled.Width, sampled.Height);
        var accent = Accent(sampled.Pixels);
        return new ArtworkPalette(edge,
            accent?.Light ?? ArtworkPalette.Fallback.AccentLight,
            accent?.Dark ?? ArtworkPalette.Fallback.AccentDark);
    }

    /// <inheritdoc cref="Palette(SKImage)"/>
    public static ArtworkPalette Palette(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        return image is null ? ArtworkPalette.Fallback : Palette(image);
    }
}

internal static class KMeans
{
    /// <summary>Centre of the largest cluster. Deterministic: seeds spread across the lightness range.
    /// Ties follow Swift: a sample joins the first of equally near centres (<c>min(by:)</c>), and the
    /// largest cluster is the last of equally large ones (<c>max(by:)</c> returns the last maximum).</summary>
    internal static OKLab? DominantCenter(IReadOnlyList<OKLab> samples, int k, int iterations = 12)
    {
        if (samples.Count == 0 || k <= 0) return null;
        var sorted = samples.OrderBy(s => s.L).ToList(); // stable, like Swift's sort
        var centers = new OKLab[k];
        for (var cluster = 0; cluster < k; cluster++)
        {
            var index = (cluster * 2 + 1) * sorted.Count / (2 * k);
            centers[cluster] = sorted[Math.Min(sorted.Count - 1, index)];
        }
        var assignment = new int[samples.Count];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            for (var i = 0; i < samples.Count; i++)
            {
                var best = 0;
                for (var c = 1; c < k; c++)
                    if (Distance(samples[i], centers[c]) < Distance(samples[i], centers[best])) best = c;
                assignment[i] = best;
            }
            for (var c = 0; c < k; c++)
            {
                double l = 0, a = 0, b = 0;
                var n = 0;
                for (var i = 0; i < samples.Count; i++)
                {
                    if (assignment[i] != c) continue;
                    l += samples[i].L; a += samples[i].A; b += samples[i].B; n++;
                }
                if (n == 0) continue;
                centers[c] = new OKLab(l / n, a / n, b / n);
            }
        }
        var counts = new int[k];
        foreach (var c in assignment) counts[c]++;
        var largest = 0;
        for (var c = 1; c < k; c++)
            if (!(counts[c] < counts[largest])) largest = c;
        return centers[largest];
    }

    private static double Distance(OKLab x, OKLab y)
    {
        double dl = x.L - y.L, da = x.A - y.A, db = x.B - y.B;
        return dl * dl + da * da + db * db;
    }
}

internal static class Bitmap
{
    /// <summary>RGBA8 pixels of <paramref name="image"/> scaled so its long side is at most <paramref name="maxSide"/>
    /// (premultiplied bytes read as colours, like the Swift CGContext), row-major.</summary>
    internal static (SRGBColor[] Pixels, int Width, int Height)? Pixels(SKImage image, int maxSide)
    {
        if (image.Width <= 0 || image.Height <= 0) return null;
        var scale = (double)maxSide / Math.Max(image.Width, image.Height);
        var width = Math.Max(1, (int)(image.Width * Math.Min(scale, 1)));
        var height = Math.Max(1, (int)(image.Height * Math.Min(scale, 1)));
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            // CoreGraphics' "medium" interpolation: bilinear with mipmaps.
            canvas.DrawImage(image, SKRect.Create(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        var bytes = bitmap.GetPixelSpan();
        var pixels = new SRGBColor[width * height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = new SRGBColor(bytes[i * 4] / 255.0, bytes[i * 4 + 1] / 255.0, bytes[i * 4 + 2] / 255.0);
        return (pixels, width, height);
    }

    /// <inheritdoc cref="Pixels(SKImage, int)"/>
    internal static (SRGBColor[] Pixels, int Width, int Height)? Pixels(SKBitmap bitmap, int maxSide)
    {
        using var image = SKImage.FromBitmap(bitmap);
        return image is null ? null : Pixels(image, maxSide);
    }
}
