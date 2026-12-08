using System.Text.Json;
using Salon.Core.Rendering;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Rendering;

/// <summary>Shared vectors in <c>Vectors/palette.json</c>: edgeColor and accent on synthetic pixel grids.</summary>
public sealed class PaletteVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("palette");

    [Theory]
    [MemberData(nameof(Cases))]
    public void Palette(string name)
    {
        var c = Vectors.Case("palette", name);
        var input = c.Input;
        var pixels = input.GetProperty("pixels").EnumerateArray().Select(p => SRGBColor.Hex(p.GetString()!)).ToList();
        switch (input.GetProperty("fn").GetString())
        {
            case "edgeColor":
            {
                var width = input.GetProperty("width").GetInt32();
                var height = input.GetProperty("height").GetInt32();
                Assert.Equal(width * height, pixels.Count);
                Assert.Equal(c.Expected.GetString(), PaletteRules.EdgeColor(pixels, width, height).HexString);
                break;
            }
            case "accent":
            {
                var accent = PaletteRules.Accent(pixels);
                if (c.Expected.ValueKind == JsonValueKind.Null)
                {
                    Assert.Null(accent);
                }
                else
                {
                    Assert.NotNull(accent);
                    Assert.Equal(c.Expected.GetProperty("light").GetString(), accent.Value.Light.HexString);
                    Assert.Equal(c.Expected.GetProperty("dark").GetString(), accent.Value.Dark.HexString);
                }
                break;
            }
            default:
                Assert.Fail($"{name}: unknown fn");
                break;
        }
    }
}
