using Salon.Core.Rendering;

namespace Salon.Core.Tests.Rendering;

/// <summary>Port of <c>PaletteTests</c> in <c>CoreLogicTests.swift</c>.</summary>
public sealed class PaletteTests
{
    [Fact]
    public void OKLabRoundTrip()
    {
        var color = SRGBColor.Hex("#7A5C22");
        Assert.Equal("#7A5C22", color.Oklab.Rgb.HexString);
    }

    [Fact]
    public void DarkPaintingGetsDeepMatLighterThanEdge()
    {
        var umber = SRGBColor.Hex("#1E150F");
        var mat = PaletteRules.AutoMat(umber).Oklch;
        Assert.Equal(0.30, mat.L, 0.005);
        Assert.True(mat.C <= 0.035 + 1e-6);
    }

    [Fact]
    public void BrightPaintingGetsLightMat()
    {
        var sky = SRGBColor.Hex("#A8BFCD");
        var mat = PaletteRules.AutoMat(sky).Oklch;
        Assert.InRange(mat.L, 0.88, 0.92);
    }

    [Fact]
    public void NeutralMatFollowsAppearance()
    {
        Assert.Equal("#2B2825", PaletteRules.MatColor(MatStyle.Neutral, new SRGBColor(0, 0, 0), darkAppearance: true).HexString);
        Assert.Equal("#E9E4DA", PaletteRules.MatColor(MatStyle.Neutral, new SRGBColor(0, 0, 0), darkAppearance: false).HexString);
    }

    [Fact]
    public void AccentKeepsHueAndFixesLightness()
    {
        var ochre = Enumerable.Repeat(SRGBColor.Hex("#D2AB45"), 40).Concat(Enumerable.Repeat(SRGBColor.Hex("#3E5B8E"), 10)).ToList();
        var accent = PaletteRules.Accent(ochre);
        Assert.NotNull(accent);
        Assert.Equal(0.45, accent.Value.Light.Oklch.L, 0.01);
        Assert.Equal(0.78, accent.Value.Dark.Oklch.L, 0.01);
        Assert.Equal(SRGBColor.Hex("#D2AB45").Oklch.H, accent.Value.Light.Oklch.H, 3.0);
    }

    [Fact]
    public void GreyPaintingFallsBackToDefaultAccent() =>
        Assert.Null(PaletteRules.Accent(Enumerable.Repeat(new SRGBColor(0.5, 0.5, 0.5), 100).ToList()));

    // Beyond the Swift suite: the k-means tie rules and the decoded-image entry point.

    [Fact]
    public void KMeansLargestClusterTieGoesToTheLastCluster()
    {
        // Five distinct samples: every cluster has one member, so Swift's max(by:) picks the last index,
        // which is the seed with the highest lightness.
        var samples = new[] { "#3E5B8E", "#B03A2E", "#D2AB45", "#2B8C5E", "#9A6AB8" }.Select(h => SRGBColor.Hex(h).Oklab).ToList();
        var center = KMeans.DominantCenter(samples, 5);
        Assert.Equal(samples.MaxBy(s => s.L), center);
    }

    [Fact]
    public void PaletteOfASolidImageUsesItsColour()
    {
        using var bitmap = Support.TestImages.Solid(200, 100, new SkiaSharp.SKColor(0xB0, 0x8A, 0x3A));
        var palette = PaletteRules.Palette(bitmap);
        Assert.Equal("#B08A3A", palette.Edge.HexString);
        var accent = PaletteRules.Accent([SRGBColor.Hex("#B08A3A"), SRGBColor.Hex("#B08A3A"), SRGBColor.Hex("#B08A3A"), SRGBColor.Hex("#B08A3A"), SRGBColor.Hex("#B08A3A")]);
        Assert.Equal(accent!.Value.Light.HexString, palette.AccentLight.HexString);
        Assert.Equal(accent.Value.Dark.HexString, palette.AccentDark.HexString);
    }

    [Fact]
    public void BitmapPixelsDownsampleLikeSwift()
    {
        using var bitmap = Support.TestImages.Solid(1000, 333, new SkiaSharp.SKColor(10, 20, 30));
        var sampled = Bitmap.Pixels(bitmap, 64);
        Assert.NotNull(sampled);
        Assert.Equal(64, sampled.Value.Width);
        Assert.Equal(21, sampled.Value.Height); // Int(333 × 0.064) = Int(21.312)
        Assert.Equal(64 * 21, sampled.Value.Pixels.Length);
        using var small = Support.TestImages.Solid(30, 20, new SkiaSharp.SKColor(10, 20, 30));
        Assert.Equal((30, 20), (Bitmap.Pixels(small, 64)!.Value.Width, Bitmap.Pixels(small, 64)!.Value.Height)); // never upsampled
    }

    [Fact]
    public void GreyImageGetsTheFallbackAccent()
    {
        using var bitmap = Support.TestImages.Solid(64, 64, new SkiaSharp.SKColor(128, 128, 128));
        var palette = PaletteRules.Palette(bitmap);
        Assert.Equal(ArtworkPalette.Fallback.AccentLight, palette.AccentLight);
        Assert.Equal(ArtworkPalette.Fallback.AccentDark, palette.AccentDark);
    }
}
