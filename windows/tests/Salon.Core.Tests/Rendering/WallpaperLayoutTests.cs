using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Tests.Support;
using SkiaSharp;

namespace Salon.Core.Tests.Rendering;

/// <summary>The full-bleed vs mat decision on a 16:10 display (MacBook-style 2880×1800).
/// Port of <c>WallpaperLayoutTests.swift</c>.</summary>
public sealed class WallpaperLayoutTests
{
    private static readonly PixelSize Display = new(2880, 1800); // 16:10

    /// <summary>Large enough sources so upscaling never interferes with the crop rule.</summary>
    private static PixelSize Work(int w, int h) => new(w * 1000, h * 1000);

    [Fact]
    public void SixteenByTenLandscapeIsFullBleed()
    {
        Assert.Equal(0, WallpaperLayout.CropFraction(Work(16, 10), Display), 1e-9);
        Assert.Equal(Presentation.FullBleed, WallpaperLayout.Presentation(Work(16, 10), Display, WorkFit.Auto));
    }

    [Fact]
    public void ThreeByTwoLandscapeIsFullBleed()
    {
        // 1 - 1.5/1.6 = 6.25% crop
        Assert.Equal(0.0625, WallpaperLayout.CropFraction(Work(3, 2), Display), 1e-9);
        Assert.Equal(Presentation.FullBleed, WallpaperLayout.Presentation(Work(3, 2), Display, WorkFit.Auto));
    }

    [Fact]
    public void FourByThreeLandscapeGoesOnMat()
    {
        // 1 - (4/3)/1.6 = 16.7% crop: over the 12% threshold.
        Assert.Equal(1 - (4.0 / 3.0) / 1.6, WallpaperLayout.CropFraction(Work(4, 3), Display), 1e-9);
        Assert.Equal(Presentation.Mat, WallpaperLayout.Presentation(Work(4, 3), Display, WorkFit.Auto));
    }

    [Fact]
    public void ThreeByFourPortraitGoesOnMat()
    {
        // 1 - 0.75/1.6 = 53% crop
        Assert.True(WallpaperLayout.CropFraction(Work(3, 4), Display) > 0.5);
        Assert.Equal(Presentation.Mat, WallpaperLayout.Presentation(Work(3, 4), Display, WorkFit.Auto));
    }

    [Fact]
    public void SquareGoesOnMat()
    {
        // 1 - 1/1.6 = 37.5% crop
        Assert.Equal(0.375, WallpaperLayout.CropFraction(Work(1, 1), Display), 1e-9);
        Assert.Equal(Presentation.Mat, WallpaperLayout.Presentation(Work(1, 1), Display, WorkFit.Auto));
    }

    [Fact]
    public void ThresholdBoundaryIsInclusive()
    {
        // Exactly 12% crop stays full-bleed.
        var ratio = 1.6 * (1 - WallpaperLayout.FullBleedCropThreshold);
        var image = new PixelSize((int)Math.Ceiling(ratio * 10_000), 10_000);
        Assert.True(WallpaperLayout.CropFraction(image, Display) <= WallpaperLayout.FullBleedCropThreshold + 1e-4);
        Assert.Equal(Presentation.FullBleed, WallpaperLayout.Presentation(image, Display, WorkFit.Auto));
    }

    [Fact]
    public void AlwaysUseMatOverridesFullBleed() =>
        Assert.Equal(Presentation.Mat, WallpaperLayout.Presentation(Work(16, 10), Display, WorkFit.Whole));

    [Fact]
    public void FillScreenCropsAnyShape()
    {
        Assert.Equal(Presentation.FullBleed, WallpaperLayout.Presentation(new PixelSize(4000, 4000), Display, WorkFit.Fill));
        Assert.Equal(Presentation.FullBleed, WallpaperLayout.Presentation(Work(3, 4), Display, WorkFit.Fill));
    }

    [Fact]
    public void FillScreenStillAvoidsBlur()
    {
        var fiveK = new PixelSize(5120, 3200);
        Assert.Equal(Presentation.Mat, WallpaperLayout.Presentation(new PixelSize(2000, 2000), fiveK, WorkFit.Fill));
    }

    [Fact]
    public void TooSmallForFullBleedGoesOnMat()
    {
        // 16:10 but would need 1.44× upscaling on a 5K display.
        var fiveK = new PixelSize(5120, 3200);
        Assert.Equal(Presentation.Mat, WallpaperLayout.Presentation(new PixelSize(3552, 2220), fiveK, WorkFit.Auto));
    }

    [Fact]
    public void MatRectFollowsTheDesign()
    {
        var canvas = new PixelSize(2880, 1800);
        var rect = WallpaperLayout.MatRect(Work(3, 4), canvas, topInset: 74, margin: MatMargin.Medium);
        var visible = 1800.0 - 74;
        Assert.Equal(Math.Round(visible * 0.76, MidpointRounding.AwayFromZero), rect.Height, 1.0);
        Assert.Equal(1440, rect.MidX, 1.0); // centred horizontally
        double top = rect.MinY - 74, bottom = 1800 - rect.MaxY;
        Assert.Equal(1.15, bottom / top, 0.01); // hung slightly above centre
    }

    [Fact]
    public void FlushMarginFillsTheVisibleHeight()
    {
        var canvas = new PixelSize(2880, 1800);
        var rect = WallpaperLayout.MatRect(Work(3, 4), canvas, topInset: 74, margin: MatMargin.Flush);
        Assert.Equal(74, rect.MinY, 1.0);   // starts just under the menu bar
        Assert.Equal(1800, rect.MaxY, 1.0); // runs to the bottom of the screen
    }

    [Fact]
    public void BottomInsetKeepsTheWorkAboveTheDock()
    {
        var canvas = new PixelSize(2880, 1800);
        var rect = WallpaperLayout.MatRect(Work(3, 4), canvas, topInset: 74, bottomInset: 140, margin: MatMargin.Flush);
        Assert.Equal(74, rect.MinY, 1.0);
        Assert.Equal(1800 - 140, rect.MaxY, 1.0);
    }

    [Fact]
    public void MatRectCapsWideWorksAtEightyPercentWidth()
    {
        var canvas = new PixelSize(2880, 1800);
        var rect = WallpaperLayout.MatRect(new PixelSize(30_000, 10_000), canvas, topInset: 0, margin: MatMargin.Small);
        Assert.Equal(2880 * 0.8, rect.Width, 1.0);
    }

    [Fact]
    public void MatRectNeverUpscalesSmallSources()
    {
        var canvas = new PixelSize(5120, 2880);
        var small = new PixelSize(1500, 2000);
        var rect = WallpaperLayout.MatRect(small, canvas, topInset: 0, margin: MatMargin.Small);
        Assert.Equal((1500.0, 2000.0), (rect.Width, rect.Height));
    }

    [Fact]
    public void RendererProducesDisplaySizedImage()
    {
        using var image = TestImages.Solid(300, 400, new SKColor(153, 102, 51));
        var display = new WallpaperRenderer.Display(new PixelSize(640, 400), TopInset: 12, BottomInset: 0, BackingScale: 2);
        var options = new WallpaperRenderer.Options(WorkFit.Auto, MatMargin.Medium, SRGBColor.Hex("#E9E4DA"));
        using var output = WallpaperRenderer.Render(image, display, options);
        Assert.NotNull(output);
        Assert.Equal(640, output.Width);
        Assert.Equal(400, output.Height);
    }
}
