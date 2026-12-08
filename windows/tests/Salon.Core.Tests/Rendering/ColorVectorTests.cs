using Salon.Core.Rendering;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Rendering;

/// <summary>Shared vectors in <c>Vectors/color.json</c>: OKLab/OKLCH conversions, autoMat and matColor.</summary>
public sealed class ColorVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("color");

    [Theory]
    [MemberData(nameof(Cases))]
    public void Color(string name)
    {
        var c = Vectors.Case("color", name);
        var input = c.Input;
        var e = c.Expected;
        SRGBColor Hex(string property) => SRGBColor.Hex(input.GetProperty(property).GetString()!);
        double Num(string property) => input.GetProperty(property).GetDouble();
        switch (input.GetProperty("fn").GetString())
        {
            case "oklab":
            {
                var lab = Hex("hex").Oklab;
                Vectors.Near(e.GetProperty("l").GetDouble(), lab.L, c.Tolerance, name + " l");
                Vectors.Near(e.GetProperty("a").GetDouble(), lab.A, c.Tolerance, name + " a");
                Vectors.Near(e.GetProperty("b").GetDouble(), lab.B, c.Tolerance, name + " b");
                break;
            }
            case "oklch":
            {
                var lch = Hex("hex").Oklch;
                Vectors.Near(e.GetProperty("l").GetDouble(), lch.L, c.Tolerance, name + " l");
                Vectors.Near(e.GetProperty("c").GetDouble(), lch.C, c.Tolerance, name + " c");
                Vectors.Near(e.GetProperty("h").GetDouble(), lch.H, c.Tolerance, name + " h");
                break;
            }
            case "roundTrip":
                Assert.Equal(e.GetString(), Hex("hex").Oklab.Rgb.HexString);
                break;
            case "lchToHex":
                Assert.Equal(e.GetString(), new OKLCH(Num("l"), Num("c"), Num("h")).Rgb.HexString);
                break;
            case "labToHex":
                Assert.Equal(e.GetString(), new OKLab(Num("l"), Num("a"), Num("b")).Rgb.HexString);
                break;
            case "autoMat":
                Assert.Equal(e.GetString(), PaletteRules.AutoMat(Hex("edge")).HexString);
                break;
            case "matColor":
            {
                var style = input.GetProperty("style").GetString() switch
                {
                    "auto" => MatStyle.Auto,
                    "neutral" => MatStyle.Neutral,
                    "custom" => MatStyle.Custom(Hex("color")),
                    var other => throw new ArgumentException(other),
                };
                var dark = input.GetProperty("darkAppearance").GetBoolean();
                Assert.Equal(e.GetString(), PaletteRules.MatColor(style, Hex("edge"), dark).HexString);
                break;
            }
            default:
                Assert.Fail($"{name}: unknown fn");
                break;
        }
    }
}
