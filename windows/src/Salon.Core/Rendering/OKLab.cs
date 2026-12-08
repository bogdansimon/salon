using System.Text.Json.Serialization;

namespace Salon.Core.Rendering;

/// <summary>A colour in OKLCH: lightness, chroma and hue in degrees (0…360).</summary>
public readonly record struct OKLCH(double L, double C, double H)
{
    public OKLab Lab
    {
        get
        {
            var radians = H * Math.PI / 180;
            return new OKLab(L, C * Math.Cos(radians), C * Math.Sin(radians));
        }
    }

    public SRGBColor Rgb => Lab.Rgb;

    // Records print every property; Lab ↔ Lch would recurse forever.
    public override string ToString() => FormattableString.Invariant($"OKLCH(L: {L}, C: {C}, H: {H})");
}

/// <summary>A colour in Björn Ottosson's OKLab (https://bottosson.github.io/posts/oklab/).</summary>
public readonly record struct OKLab(double L, double A, double B)
{
    public OKLCH Lch
    {
        get
        {
            var c = Math.Sqrt(A * A + B * B);
            var h = Math.Atan2(B, A) * 180 / Math.PI;
            if (h < 0) h += 360;
            return new OKLCH(L, c, h);
        }
    }

    // Records print every property; Lab ↔ Lch would recurse forever.
    public override string ToString() => FormattableString.Invariant($"OKLab(L: {L}, A: {A}, B: {B})");

    /// <summary>Back to sRGB, clamped into gamut.</summary>
    public SRGBColor Rgb
    {
        get
        {
            var l_ = L + 0.3963377774 * A + 0.2158037573 * B;
            var m_ = L - 0.1055613458 * A - 0.0638541728 * B;
            var s_ = L - 0.0894841775 * A - 1.2914855480 * B;
            double l3 = l_ * l_ * l_, m3 = m_ * m_ * m_, s3 = s_ * s_ * s_;
            static double Gamma(double v)
            {
                var c = Math.Min(Math.Max(v, 0), 1);
                return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
            }
            return new SRGBColor(
                Gamma(4.0767416621 * l3 - 3.3077115913 * m3 + 0.2309699292 * s3),
                Gamma(-1.2684380046 * l3 + 2.6097574011 * m3 - 0.3413193965 * s3),
                Gamma(-0.0041960863 * l3 - 0.7034186147 * m3 + 1.7076147010 * s3));
        }
    }
}

/// <summary>OKLab/OKLCH conversions. Port of the extensions in <c>SRGBColor.swift</c>.</summary>
public readonly partial record struct SRGBColor
{
    [JsonIgnore]
    public OKLab Oklab
    {
        get
        {
            static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            double r = Linear(Red), g = Linear(Green), b = Linear(Blue);
            var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            return new OKLab(
                0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }
    }

    [JsonIgnore]
    public OKLCH Oklch => Oklab.Lch;
}
