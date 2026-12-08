using System.Text.Json.Serialization;

namespace Salon.Core.Rendering;

/// <summary>Colours derived from a painting: the auto mat's edge colour and the UI accent.
/// Port of <c>ArtworkPalette</c> in <c>Palette.swift</c>; the rules are in <c>PaletteRules</c>.</summary>
public sealed record ArtworkPalette(
    [property: JsonPropertyName("edge")] SRGBColor Edge,
    [property: JsonPropertyName("accentLight")] SRGBColor AccentLight,
    [property: JsonPropertyName("accentDark")] SRGBColor AccentDark)
{
    public static ArtworkPalette Fallback { get; } = new(SRGBColor.Hex("#8F846B"), SRGBColor.Hex("#7A5C22"), SRGBColor.Hex("#D4B678"));
}
