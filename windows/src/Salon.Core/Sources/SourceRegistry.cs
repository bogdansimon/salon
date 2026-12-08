using System.Globalization;
using System.Text;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>Every source Salon knows. To add a museum: write <c>&lt;Name&gt;Source.cs</c> and add it here.
/// Port of <c>SourceRegistry.swift</c>.</summary>
public static class SourceRegistry
{
    public static IReadOnlyList<IArtSource> All(IHttpClient http, ICatalogStore catalogs) =>
    [
        new MetSource(http),
        new ArtInstituteSource(http),
        new ClevelandSource(http),
        new RijksmuseumSource(http, catalogs),
        new SMKSource(http),
        new WikidataSource(http, catalogs),
    ];
}

/// <summary>Small Foundation equivalents the adapters share (<c>URL(string:)</c>, <c>Int(_:)</c>,
/// <c>shuffled()</c>, <c>randomElement()</c>, <c>removingPercentEncoding</c>…).</summary>
internal static class SourceSupport
{
    /// <summary><c>URL(string:)</c>: an absolute URL, or null.</summary>
    public static Uri? Url(string? text) =>
        text is not null && Uri.TryCreate(text, UriKind.Absolute, out var url) ? url : null;

    /// <summary>Swift's <c>Int(_ text: String)</c>: an optional sign and ASCII digits only.</summary>
    public static int? Int(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        foreach (var c in text.AsSpan(text[0] is '+' or '-' ? 1 : 0))
            if (c is < '0' or > '9') return null;
        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary><c>$0.prefix(1).uppercased() + $0.dropFirst()</c>.</summary>
    public static string CapitalizeFirst(string text)
    {
        if (text.Length == 0) return text;
        var first = StringInfo.GetNextTextElementLength(text);
        return text[..first].ToUpperInvariant() + text[first..];
    }

    /// <summary><c>Double.rounded()</c>: half away from zero.</summary>
    public static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>Swift's <c>shuffled()</c>: a uniform Fisher–Yates shuffle, through <see cref="SalonRandom"/>.</summary>
    public static List<T> Shuffled<T>(IEnumerable<T> items)
    {
        var list = items.ToList();
        var random = SalonRandom.Current;
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    /// <summary>The selected types this source supports, in a stable order (Swift's Set order is unspecified).</summary>
    public static List<ObjectType> SupportedSelection(IReadOnlySet<ObjectType> selected, IReadOnlySet<ObjectType> supported) =>
        selected.Where(supported.Contains).Distinct().Order().ToList();

    /// <summary><c>randomElement()</c>: null for an empty list.</summary>
    public static T? RandomElement<T>(IReadOnlyList<T> items) where T : class =>
        items.Count == 0 ? null : items[SalonRandom.Index(items.Count)];

    /// <summary><c>String.removingPercentEncoding</c>: null when a %-sequence is malformed or the bytes aren't UTF-8.</summary>
    public static string? RemovingPercentEncoding(string text)
    {
        var bytes = new List<byte>(text.Length);
        var buffer = new byte[4];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '%')
            {
                if (i + 2 >= text.Length || !IsHex(text[i + 1]) || !IsHex(text[i + 2])) return null;
                bytes.Add(byte.Parse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 2;
                continue;
            }
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                var count = Encoding.UTF8.GetBytes(text.AsSpan(i, 2), buffer);
                bytes.AddRange(buffer.AsSpan(0, count).ToArray());
                i++;
                continue;
            }
            var n = Encoding.UTF8.GetBytes(text.AsSpan(i, 1), buffer);
            bytes.AddRange(buffer.AsSpan(0, n).ToArray());
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes.ToArray());
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static bool IsHex(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    /// <summary><c>trimmingCharacters(in: .whitespaces)</c>: spaces and tabs, not newlines.</summary>
    public static string TrimSpaces(string text)
    {
        static bool IsSpace(char c) => c == '\t' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;
        int start = 0, end = text.Length;
        while (start < end && IsSpace(text[start])) start++;
        while (end > start && IsSpace(text[end - 1])) end--;
        return text[start..end];
    }

    /// <summary>Swift's <c>prefix(n)</c> on a string.</summary>
    public static string Prefix(string text, int count) => text.Length <= count ? text : text[..count];
}
