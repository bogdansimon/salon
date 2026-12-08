using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Salon.App.Themes;

/// <summary>Reads the design tokens of Themes/Tokens.xaml from code, for the few places that build UI in code
/// (inline hyperlinks, title-bar colours). XAML uses {ThemeResource ...} directly.</summary>
public static class Tokens
{
    /// <summary>A colour token ("SalonInkColor") for the light or dark theme.</summary>
    public static Color ThemeColor(string key, bool dark)
    {
        if (ThemeDictionary(dark) is { } dictionary && dictionary.TryGetValue(key, out var value) && value is Color color)
            return color;
        return Microsoft.UI.Colors.Gray;
    }

    /// <summary>A brush token ("SalonInkBrush") for the light or dark theme, as a new brush.</summary>
    public static SolidColorBrush ThemeBrush(string key, bool dark)
    {
        var colorKey = key.EndsWith("Brush", StringComparison.Ordinal) ? key[..^"Brush".Length] + "Color" : key;
        return new SolidColorBrush(ThemeColor(colorKey, dark));
    }

    /// <summary>A brush token for the theme an element is shown in.</summary>
    public static SolidColorBrush ThemeBrush(string key, FrameworkElement element) => ThemeBrush(key, Accent.IsDark(element));

    /// <summary>A number token ("SalonPopoverWidth").</summary>
    public static double Double(string key, double fallback = 0) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is double number ? number : fallback;

    private static ResourceDictionary? ThemeDictionary(bool dark)
    {
        var name = dark ? "Dark" : "Light";
        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(name, out var theme) && theme is ResourceDictionary dictionary
                && dictionary.ContainsKey("SalonInkColor"))
                return dictionary;
        }
        return null;
    }
}
