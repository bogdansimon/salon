using System.Text.RegularExpressions;
using Salon.Core.Support;

namespace Salon.Core.Models;

/// <summary>The museum's artist line, split for the wall label: life years go next to the
/// name, the nationality goes under it. Port of <c>SalonCore/Models/ArtistDetails.swift</c>.
/// <code>
/// "Dutch, Zundert 1853–1890 Auvers-sur-Oise" → "1853–1890", "Dutch"
/// "Danish, born 1843"                         → "born 1843", "Danish"
/// "Flemish, active 1620–1650"                 → "active 1620–1650", "Flemish"
/// "Dutch, ca. 1600–1650"                      → "c. 1600–1650", "Dutch"
/// "Canadian, 1850–1920"                       → "1850–1920", "Canadian"
/// "French"                                    → null, "French"
/// </code></summary>
public sealed partial record ArtistDetails
{
    private static readonly string[] ActiveWords = ["active", "fl.", "working", "documented"];
    private static readonly string[] DateWords = ["born", "died", "active", "fl.", "working", "documented", "c.", "ca", "circa", "about"];

    public string? Lifespan { get; init; }
    public string? Nationality { get; init; }

    public ArtistDetails(string? details)
    {
        if (Text.Clean(details) is not { } text) return;
        var years = Text.Years(text);
        if (years.Count == 0)
        {
            Nationality = text;
            return;
        }

        var first = years[0];
        var lower = text.ToLowerInvariant();
        var range = years.Count >= 2 ? $"{first}–{years[1]}" : $"{first}";
        if (ActiveWords.Any(word => lower.Contains(word, StringComparison.Ordinal)))
            Lifespan = $"active {range}";
        else if (years.Count == 1 && lower.Contains("born", StringComparison.Ordinal))
            Lifespan = $"born {first}";
        else if (years.Count == 1 && lower.Contains("died", StringComparison.Ordinal))
            Lifespan = $"died {first}";
        else
            Lifespan = (Circa().IsMatch(lower) ? "c. " : "") + range;

        // The nationality is the first part before any date ("Dutch" of "Dutch, Zundert 1853…").
        var prefixLength = 0;
        while (prefixLength < text.Length && !char.IsNumber(text, prefixLength))
            prefixLength += char.IsSurrogatePair(text, prefixLength) ? 2 : 1;
        // Swift's split(separator:) omits empty pieces.
        var firstPart = text[..prefixLength].Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var head = Text.Clean(firstPart);
        if (head is not null && !StartsWithDateWord(head))
            Nationality = head;
    }

    /// <summary>Whether <paramref name="head"/> opens with a whole date word: "ca. 1600", "ca",
    /// "born Paris", "fl.1620" do; "Canadian", "Catalan", "Cambodian" don't — the word must not
    /// run on into more letters.</summary>
    private static bool StartsWithDateWord(string head)
    {
        var lower = head.ToLowerInvariant();
        return DateWords.Any(word =>
            lower.StartsWith(word, StringComparison.Ordinal)
            && (lower.Length == word.Length || !IsLetterOrMark(lower, word.Length)));
    }

    // Swift's Character.isLetter looks at the whole grapheme, so a letter's combining marks count too.
    private static bool IsLetterOrMark(string s, int index) =>
        char.IsLetter(s, index) || char.GetUnicodeCategory(s, index) is
            System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark
            or System.Globalization.UnicodeCategory.EnclosingMark;

    [GeneratedRegex(@"\b(c\.|ca\.?|circa|about)\s*\d")]
    private static partial Regex Circa();
}
