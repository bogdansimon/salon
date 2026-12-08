using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Storage;
using Salon.Core.Tests.Support;
using SkiaSharp;

namespace Salon.Core.Tests.Rendering;

/// <summary>Pixel checks on the SkiaSharp renderer and decoder: the mat, the shadow, full-bleed,
/// EXIF orientation and the JPEG output.</summary>
public sealed class RendererTests : IDisposable
{
    private static readonly SKColor Ochre = new(153, 102, 51);
    private static readonly SRGBColor MatColor = SRGBColor.Hex("#E9E4DA");
    private static readonly SKColor Mat = new(0xE9, 0xE4, 0xDA);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "salon-render-tests-" + Guid.NewGuid().ToString("N"));

    public RendererTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }

    private static SKBitmap Pixels(SKImage image)
    {
        var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
        return bitmap;
    }

    private static void AssertColor(SKColor expected, SKColor actual, int tolerance, string what)
    {
        var ok = Math.Abs(expected.Red - actual.Red) <= tolerance && Math.Abs(expected.Green - actual.Green) <= tolerance
                 && Math.Abs(expected.Blue - actual.Blue) <= tolerance;
        Assert.True(ok, $"{what}: expected {expected} ± {tolerance}, got {actual}");
    }

    private static int Sum(SKColor c) => c.Red + c.Green + c.Blue;

    [Fact]
    public void MatShowsTheMatTheWorkAndItsShadow()
    {
        using var image = TestImages.Solid(300, 400, Ochre);
        var display = new WallpaperRenderer.Display(new PixelSize(640, 400), TopInset: 12, BottomInset: 0, BackingScale: 2);
        var options = new WallpaperRenderer.Options(WorkFit.Auto, MatMargin.Medium, MatColor);
        using var output = WallpaperRenderer.Render(image, display, options);
        Assert.NotNull(output);
        Assert.Equal((640, 400), (output.Width, output.Height));
        Assert.Equal(SKAlphaType.Opaque, output.AlphaType);
        using var pixels = Pixels(output);

        foreach (var (x, y) in new[] { (0, 0), (639, 0), (0, 399), (639, 399) })
            AssertColor(Mat, pixels.GetPixel(x, y), 0, $"corner ({x}, {y})");

        var rect = WallpaperLayout.MatRect(new PixelSize(300, 400), display.Size, 12, 0, MatMargin.Medium);
        int left = (int)rect.MinX, top = (int)rect.MinY, right = (int)rect.MaxX, bottom = (int)rect.MaxY;
        AssertColor(Ochre, pixels.GetPixel((int)rect.MidX, (int)rect.MidY), 1, "centre of the work");
        AssertColor(Ochre, pixels.GetPixel(left + 2, top + 2), 2, "inside the top-left of the work");
        AssertColor(Ochre, pixels.GetPixel(right - 3, bottom - 3), 2, "inside the bottom-right of the work");

        // The shadow falls below the work: darker than the mat just under it, fading out further down.
        var justBelow = pixels.GetPixel((int)rect.MidX, bottom + 3);
        var furtherBelow = pixels.GetPixel((int)rect.MidX, bottom + 40);
        Assert.True(Sum(justBelow) < Sum(Mat) - 6, $"shadow just below the work: {justBelow}");
        Assert.True(Sum(furtherBelow) <= Sum(Mat) && Sum(furtherBelow) > Sum(justBelow), $"shadow fades: {furtherBelow} vs {justBelow}");
        // Little shadow above the work (the light comes from above).
        var above = pixels.GetPixel((int)rect.MidX, top - 3);
        Assert.True(Sum(above) > Sum(justBelow), $"less shadow above ({above}) than below ({justBelow})");
    }

    [Fact]
    public void FullBleedCoversTheWholeCanvas()
    {
        // 3:2 on 16:10 with "Fill screen": cropped at the sides, no mat and no gaps.
        using var image = TestImages.Solid(1200, 800, Ochre);
        var display = new WallpaperRenderer.Display(new PixelSize(800, 500), TopInset: 0, BottomInset: 0, BackingScale: 1);
        using var output = WallpaperRenderer.Render(image, display, new WallpaperRenderer.Options(WorkFit.Fill, MatMargin.Medium, MatColor));
        Assert.NotNull(output);
        Assert.Equal((800, 500), (output.Width, output.Height));
        using var pixels = Pixels(output);
        for (var y = 0; y < 500; y++)
            for (var x = 0; x < 800; x++)
                AssertColor(Ochre, pixels.GetPixel(x, y), 1, $"pixel ({x}, {y})");
    }

    [Fact]
    public void FullBleedIsCentred()
    {
        // Left third red, middle blue, right third green; the 16:10 crop of a 2:1 image keeps the middle.
        using var image = new SKBitmap(new SKImageInfo(1000, 500, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(image))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            using var green = new SKPaint { Color = SKColors.Lime };
            canvas.DrawRect(SKRect.Create(0, 0, 50, 500), red);
            canvas.DrawRect(SKRect.Create(950, 0, 50, 500), green);
        }
        var display = new WallpaperRenderer.Display(new PixelSize(800, 500), TopInset: 0, BottomInset: 0, BackingScale: 1);
        using var output = WallpaperRenderer.Render(image, display, new WallpaperRenderer.Options(WorkFit.Fill, MatMargin.Medium, MatColor));
        using var pixels = Pixels(output!);
        // 2:1 → 1.6:1 crops 100 px each side: the red and green strips are gone.
        AssertColor(SKColors.Blue, pixels.GetPixel(1, 250), 2, "left edge");
        AssertColor(SKColors.Blue, pixels.GetPixel(798, 250), 2, "right edge");
    }

    [Fact]
    public void RenderedJpegRoundTrips()
    {
        using var image = TestImages.Solid(300, 400, Ochre);
        var display = new WallpaperRenderer.Display(new PixelSize(640, 400), TopInset: 0, BottomInset: 0, BackingScale: 1);
        using var output = WallpaperRenderer.Render(image, display, new WallpaperRenderer.Options(WorkFit.Whole, MatMargin.Small, MatColor));
        var path = Path.Combine(directory, "wallpaper.jpg");
        WallpaperRenderer.WriteJpeg(output!, path);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, bytes[..2]);
        Assert.Equal(new PixelSize(640, 400), ImageInspector.PixelSize(path));
        using var decoded = ImageInspector.Decode(path, 10_000);
        Assert.NotNull(decoded);
        using var pixels = Pixels(decoded);
        AssertColor(Mat, pixels.GetPixel(4, 4), 3, "mat after JPEG");
        AssertColor(Ochre, pixels.GetPixel(320, 200), 3, "work after JPEG");
    }

    [Fact]
    public void WriteJpegQualityChangesTheSize()
    {
        using var noise = new SKBitmap(new SKImageInfo(256, 256, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var random = new Random(7);
        for (var y = 0; y < 256; y++)
            for (var x = 0; x < 256; x++)
                noise.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
        using var image = SKImage.FromBitmap(noise);
        string high = Path.Combine(directory, "high.jpg"), low = Path.Combine(directory, "low.jpg");
        WallpaperRenderer.WriteJpeg(image, high);
        WallpaperRenderer.WriteJpeg(image, low, quality: 0.3);
        Assert.True(new FileInfo(high).Length > new FileInfo(low).Length);
    }

    // Decoding

    /// <summary>A 40×20 JPEG, left half red and right half blue, with an EXIF orientation tag (none when null).</summary>
    private string OrientedJpeg(int? orientation)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(40, 20, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(SKRect.Create(0, 0, 20, 20), red);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = data.ToArray();
        var path = Path.Combine(directory, $"oriented-{orientation?.ToString() ?? "none"}.jpg");
        File.WriteAllBytes(path, orientation is { } o ? WithExifOrientation(jpeg, o) : jpeg);
        return path;
    }

    /// <summary>Inserts an APP1 Exif segment holding only the orientation tag (0x0112) right after SOI.</summary>
    internal static byte[] WithExifOrientation(byte[] jpeg, int orientation)
    {
        byte[] tiff =
        [
            (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, // big-endian header, IFD0 at offset 8
            0x00, 0x01,                                             // one entry
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01,         // Orientation, SHORT, count 1
            0x00, (byte)orientation, 0x00, 0x00,                    // value
            0x00, 0x00, 0x00, 0x00,                                 // no next IFD
        ];
        byte[] exifHeader = [(byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0];
        var length = 2 + exifHeader.Length + tiff.Length;
        var segment = new List<byte> { 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) };
        segment.AddRange(exifHeader);
        segment.AddRange(tiff);
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }

    [Theory]
    [InlineData(1, 40, 20, "red", "blue", "left", "right")]   // as stored
    [InlineData(3, 40, 20, "blue", "red", "left", "right")]   // rotated 180°
    [InlineData(6, 20, 40, "red", "blue", "top", "bottom")]   // stored column 0 is the visual top
    [InlineData(8, 20, 40, "blue", "red", "top", "bottom")]   // stored column 0 is the visual bottom
    [InlineData(2, 40, 20, "blue", "red", "left", "right")]   // mirrored
    [InlineData(5, 20, 40, "red", "blue", "top", "bottom")]   // transposed
    public void DecodeAppliesTheExifOrientation(int orientation, int width, int height, string first, string second, string firstWhere, string secondWhere)
    {
        var path = OrientedJpeg(orientation);
        Assert.Equal(new PixelSize(width, height), ImageInspector.PixelSize(path));
        using var decoded = ImageInspector.Decode(path, 1000);
        Assert.NotNull(decoded);
        Assert.Equal((width, height), (decoded.Width, decoded.Height));
        using var pixels = Pixels(decoded);
        SKColor Named(string name) => name == "red" ? SKColors.Red : SKColors.Blue;
        var (a, b) = firstWhere == "left"
            ? (pixels.GetPixel(5, height / 2), pixels.GetPixel(width - 6, height / 2))
            : (pixels.GetPixel(width / 2, 5), pixels.GetPixel(width / 2, height - 6));
        AssertColor(Named(first), a, 40, $"{firstWhere} of orientation {orientation}");
        AssertColor(Named(second), b, 40, $"{secondWhere} of orientation {orientation}");
    }

    [Fact]
    public void DecodeDownsamplesLargeImagesAndKeepsTheAspectRatio()
    {
        var path = Path.Combine(directory, "large.jpg");
        File.WriteAllBytes(path, TestImages.JpegData(4000, 3000));
        using var decoded = ImageInspector.Decode(path, 1000);
        Assert.NotNull(decoded);
        Assert.Equal((1000, 750), (decoded.Width, decoded.Height));
        using var pixels = Pixels(decoded);
        AssertColor(new SKColor(128, 115, 77), pixels.GetPixel(500, 375), 4, "colour after downsampling");
    }

    [Fact]
    public void DecodeDownsamplesRotatedImagesByTheirLongSide()
    {
        var jpeg = WithExifOrientation(TestImages.JpegData(3000, 1000), 6);
        var path = Path.Combine(directory, "rotated-large.jpg");
        File.WriteAllBytes(path, jpeg);
        using var decoded = ImageInspector.Decode(path, 600);
        Assert.NotNull(decoded);
        Assert.Equal((200, 600), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void DecodeNeverUpsamples()
    {
        var path = Path.Combine(directory, "small.jpg");
        File.WriteAllBytes(path, TestImages.JpegData(300, 200));
        using var decoded = ImageInspector.Decode(path, 1000);
        Assert.NotNull(decoded);
        Assert.Equal((300, 200), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void DecodeReturnsNullForUnreadableFiles()
    {
        var garbage = Path.Combine(directory, "garbage.jpg");
        File.WriteAllBytes(garbage, [1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Null(ImageInspector.Decode(garbage, 1000));
        Assert.Null(ImageInspector.Decode(Path.Combine(directory, "missing.jpg"), 1000));
    }

    [Fact]
    public void DecodedImageRendersAndFeedsThePalette()
    {
        var path = Path.Combine(directory, "work.jpg");
        File.WriteAllBytes(path, TestImages.JpegData(1200, 1600));
        using var decoded = ImageInspector.Decode(path, 800);
        Assert.NotNull(decoded);
        Assert.Equal((600, 800), (decoded.Width, decoded.Height));
        var palette = PaletteRules.Palette(decoded);
        AssertColor(new SKColor(128, 115, 77), WallpaperRenderer.ToSKColor(palette.Edge), 4, "edge colour");
    }
}
