using System.Text.Json;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Rendering;

/// <summary>Shared vectors in <c>Vectors/layout.json</c>: cropFraction, fillScale, presentation and matRect.</summary>
public sealed class LayoutVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("layout");

    internal static PixelSize Size(JsonElement e) => new(e.GetProperty("width").GetInt32(), e.GetProperty("height").GetInt32());

    private static WorkFit Fit(string raw) => raw switch
    {
        "whole" => WorkFit.Whole,
        "auto" => WorkFit.Auto,
        "fill" => WorkFit.Fill,
        _ => throw new ArgumentException(raw),
    };

    private static MatMargin Margin(string raw) => raw switch
    {
        "none" => MatMargin.Flush,
        "small" => MatMargin.Small,
        "medium" => MatMargin.Medium,
        "large" => MatMargin.Large,
        _ => throw new ArgumentException(raw),
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Layout(string name)
    {
        var c = Vectors.Case("layout", name);
        var input = c.Input;
        switch (input.GetProperty("fn").GetString())
        {
            case "cropFraction":
                Vectors.Near(c.Expected.GetDouble(),
                    WallpaperLayout.CropFraction(Size(input.GetProperty("image")), Size(input.GetProperty("display"))), c.Tolerance, name);
                break;
            case "fillScale":
            {
                var actual = WallpaperLayout.FillScale(Size(input.GetProperty("image")), Size(input.GetProperty("display")));
                if (c.Expected.ValueKind == JsonValueKind.String)
                {
                    Assert.Equal("Infinity", c.Expected.GetString());
                    Assert.True(double.IsPositiveInfinity(actual), $"{name}: expected infinity, got {actual}");
                }
                else Vectors.Near(c.Expected.GetDouble(), actual, c.Tolerance, name);
                break;
            }
            case "presentation":
            {
                var actual = WallpaperLayout.Presentation(Size(input.GetProperty("image")), Size(input.GetProperty("display")),
                                                          Fit(input.GetProperty("fit").GetString()!));
                Assert.Equal(c.Expected.GetString(), actual == Presentation.FullBleed ? "fullBleed" : "mat");
                break;
            }
            case "matRect":
            {
                var rect = WallpaperLayout.MatRect(Size(input.GetProperty("image")), Size(input.GetProperty("canvas")),
                    input.GetProperty("topInset").GetDouble(), input.GetProperty("bottomInset").GetDouble(),
                    Margin(input.GetProperty("margin").GetString()!));
                var e = c.Expected;
                Assert.Equal(
                    (e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("width").GetDouble(), e.GetProperty("height").GetDouble()),
                    (rect.X, rect.Y, rect.Width, rect.Height));
                break;
            }
            default:
                Assert.Fail($"{name}: unknown fn");
                break;
        }
    }
}
