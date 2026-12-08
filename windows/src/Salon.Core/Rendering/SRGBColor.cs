using System.Globalization;
using System.Text.Json.Serialization;

namespace Salon.Core.Rendering;

/// <summary>An sRGB colour with 0…1 components. JSON: <c>{"blue":…,"green":…,"red":…}</c>.
/// Port of <c>SalonCore/Rendering/SRGBColor.swift</c>; the OKLab conversions live in <c>OKLab.cs</c>.</summary>
public readonly partial record struct SRGBColor(
    [property: JsonPropertyName("red")] double Red,
    [property: JsonPropertyName("green")] double Green,
    [property: JsonPropertyName("blue")] double Blue)
{
    /// <summary>"#7A5C22" or "7A5C22"; null when it isn't six hex digits.</summary>
    public static SRGBColor? FromHex(string hex)
    {
        var digits = hex.StartsWith('#') ? hex[1..] : hex;
        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
            return null;
        return new SRGBColor(((value >> 16) & 0xFF) / 255.0, ((value >> 8) & 0xFF) / 255.0, (value & 0xFF) / 255.0);
    }

    /// <summary>For literals known to be valid.</summary>
    public static SRGBColor Hex(string hex) => FromHex(hex) ?? throw new ArgumentException($"Bad hex colour '{hex}'.", nameof(hex));

    /// <summary>"#7A5C22": each component clamped to 0…1 and rounded from v × 255 (half away from zero, like Swift).</summary>
    [JsonIgnore]
    public string HexString => $"#{Byte(Red):X2}{Byte(Green):X2}{Byte(Blue):X2}";

    /// <summary>The component as a byte, rounded the way <see cref="HexString"/> does.</summary>
    public static int Byte(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255, MidpointRounding.AwayFromZero);
}
