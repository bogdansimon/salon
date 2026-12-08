using System.Text.RegularExpressions;

namespace Salon.Core.Support;

/// <summary>Port of <c>SalonCore/Support/Text.swift</c>.</summary>
public static partial class Text
{
    private static readonly (string Entity, string Value)[] Entities =
    [
        ("&amp;", "&"), ("&quot;", "\""), ("&#39;", "’"), ("&apos;", "’"), ("&nbsp;", " "), ("&lt;", "<"), ("&gt;", ">"),
    ];

    /// <summary>Turns museum HTML snippets into plain text: drops tags, decodes common entities,
    /// collapses whitespace. Returns null for empty results.</summary>
    public static string? Plain(string? html)
    {
        if (html is null) return null;
        var text = ParagraphBreak().Replace(html, "\n\n");
        text = LineBreak().Replace(text, "\n");
        text = Tag().Replace(text, "");
        foreach (var (entity, value) in Entities) text = text.Replace(entity, value, StringComparison.Ordinal);
        text = SpacesAndTabs().Replace(text, " ");
        text = TrimWhitespace(text);
        return text.Length == 0 ? null : text;
    }

    /// <summary>Non-empty trimmed string or null.</summary>
    public static string? Clean(string? value)
    {
        var trimmed = value is null ? "" : TrimWhitespace(value);
        return trimmed.Length == 0 ? null : trimmed;
    }

    /// <summary>Splits "Vincent van Gogh (Dutch, 1853–1890)" into name and details.
    /// Handles the Art Institute's newline form ("Name\nDutch, 1853–1890") too.</summary>
    public static (string? Name, string? Details) SplitArtist(string? display)
    {
        var clean = Clean(display);
        if (clean is null) return (null, null);
        var newline = clean.IndexOf('\n');
        if (newline >= 0) return (Clean(clean[..newline]), Clean(clean[(newline + 1)..]));
        var open = clean.IndexOf('(');
        if (open >= 0 && clean.EndsWith(')'))
            return (Clean(clean[..open]), Clean(clean[(open + 1)..^1]));
        return (clean, null);
    }

    /// <summary>Extracts the Q-id from a Wikidata URL such as https://www.wikidata.org/wiki/Q18689458.</summary>
    public static string? WikidataId(string? value)
    {
        if (value is null) return null;
        var match = QidAtEnd().Match(value);
        return match.Success ? match.Value : null;
    }

    /// <summary>Every 3–4 digit number: "Dutch, Zundert 1853–1890 Auvers" → [1853, 1890].</summary>
    public static IReadOnlyList<int> Years(string? text)
    {
        if (text is null) return [];
        var years = new List<int>();
        foreach (Match match in Digits().Matches(text))
            if (match.Length is >= 3 and <= 4) years.Add(int.Parse(match.Value, System.Globalization.CultureInfo.InvariantCulture));
        return years;
    }

    /// <summary>Swift's <c>trimmingCharacters(in: .whitespacesAndNewlines)</c>.</summary>
    public static string TrimWhitespace(string value) => value.Trim();

    [GeneratedRegex(@"</p>\s*<p[^>]*>")] private static partial Regex ParagraphBreak();
    [GeneratedRegex(@"<br\s*/?>")] private static partial Regex LineBreak();
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex("[ \t]+")] private static partial Regex SpacesAndTabs();
    [GeneratedRegex("Q[0-9]+$")] private static partial Regex QidAtEnd();
    // Swift's \d matches Unicode digits; ASCII is what museum data carries.
    [GeneratedRegex("[0-9]+")] private static partial Regex Digits();
}
