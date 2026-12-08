using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Salon.Core.Rendering;
using Windows.UI;

namespace Salon.App.Themes;

/// <summary>The runtime accent: a muted tone from the current painting, used for the Saved state and the
/// selection only (Theme.Palette.accent / accentSoft). Light and dark come from the work's
/// <see cref="ArtworkPalette"/>; without one, the fallback palette.</summary>
public static class Accent
{
    /// <summary>The accent for the given theme.</summary>
    public static Color AccentColor(ArtworkPalette? palette, bool dark)
    {
        var p = palette ?? ArtworkPalette.Fallback;
        return ToColor(dark ? p.AccentDark : p.AccentLight, 255);
    }

    /// <summary>The accent at 10 % (light) or 14 % (dark): the Saved button's wash.</summary>
    public static Color SoftAccentColor(ArtworkPalette? palette, bool dark)
    {
        var p = palette ?? ArtworkPalette.Fallback;
        return ToColor(dark ? p.AccentDark : p.AccentLight, dark ? (byte)36 : (byte)26);
    }

    public static SolidColorBrush Brush(ArtworkPalette? palette, bool dark) => new(AccentColor(palette, dark));

    public static SolidColorBrush SoftBrush(ArtworkPalette? palette, bool dark) => new(SoftAccentColor(palette, dark));

    /// <summary>The accent for the theme an element is shown in.</summary>
    public static SolidColorBrush Brush(ArtworkPalette? palette, FrameworkElement element) => Brush(palette, IsDark(element));

    public static SolidColorBrush SoftBrush(ArtworkPalette? palette, FrameworkElement element) => SoftBrush(palette, IsDark(element));

    /// <summary>True when the element is shown in the dark theme.</summary>
    public static bool IsDark(FrameworkElement element) => element.ActualTheme == ElementTheme.Dark;

    /// <summary>An sRGB colour as a XAML colour.</summary>
    public static Color ToColor(SRGBColor rgb, byte alpha = 255) =>
        Windows.UI.Color.FromArgb(alpha, (byte)SRGBColor.Byte(rgb.Red), (byte)SRGBColor.Byte(rgb.Green), (byte)SRGBColor.Byte(rgb.Blue));

    /// <summary>A XAML colour as sRGB (alpha dropped).</summary>
    public static SRGBColor ToSRGB(Color color) => new(color.R / 255.0, color.G / 255.0, color.B / 255.0);
}
