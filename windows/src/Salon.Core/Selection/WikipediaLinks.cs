using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Salon.Core.Models;
using Salon.Core.Sources;
using Salon.Core.Support;

namespace Salon.Core.Selection;

/// <summary>Finds the English Wikipedia pages for a work's artist and title, so the wall
/// label can link them. A wrong link is worse than none, so every match is checked:
///
/// - Artist: a Wikidata person whose occupation is an artist's and whose life
///   dates agree with the museum's ("Dutch, 1632–1675" → born 1632, died 1675).
/// - Work: a Wikidata item by that same artist whose title matches; when several
///   match, only the one whose year also matches.
///
/// When the source already gives the work's Wikidata id, both come straight from it.
/// Port of <c>WikipediaLinks.swift</c>.</summary>
public sealed partial class WikipediaLinks(IHttpClient http)
{
    private const string Api = "https://www.wikidata.org/w/api.php";
    /// <summary>Short, so a slow Wikidata never holds up a wallpaper change for long.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <summary>Returns the artwork with <c>ArtistWikipediaUrl</c>, <c>TitleWikipediaUrl</c> and
    /// <c>MuseumWikipediaUrl</c> filled where a page was found. A work matched by search also
    /// gets its <c>WikidataId</c>, which lets <see cref="WikipediaSummary"/> fill a missing description.
    /// When the museum gives no artist dates, the matched artist's Wikidata dates fill them.</summary>
    public async Task<Artwork> EnrichAsync(Artwork artwork, CancellationToken cancellationToken = default)
    {
        var result = artwork;
        WBEntity? work = null;
        try
        {
            if (artwork.WikidataId is { } id)
            {
                work = (await EntitiesAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id);
                result = result with { TitleWikipediaUrl = work?.EnglishWikipediaUrl() };
                if (IsNamedArtist(artwork.Artist) && work?.ItemId("P170") is { } creatorId
                    && (await EntitiesAsync([creatorId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(creatorId) is { } creator
                    && creator.IsHuman())
                {
                    result = result with
                    {
                        ArtistWikipediaUrl = creator.EnglishWikipediaUrl(),
                        ArtistDetails = artwork.ArtistDetails ?? creator.Lifespan(),
                    };
                }
            }
            else if (artwork.Artist is { } name
                     && await FindArtistAsync(name, artwork.ArtistDetails, cancellationToken).ConfigureAwait(false) is { } artistMatch)
            {
                var (artistId, artist) = artistMatch;
                result = result with
                {
                    ArtistWikipediaUrl = artist.EnglishWikipediaUrl(),
                    ArtistDetails = artwork.ArtistDetails ?? artist.Lifespan(),
                };
                if (await FindWorkAsync(artwork.Title, FirstYear(artwork.Date), artistId, cancellationToken).ConfigureAwait(false) is { } workMatch)
                {
                    var (workId, found) = workMatch;
                    work = found;
                    result = result with { TitleWikipediaUrl = found.EnglishWikipediaUrl(), WikidataId = workId };
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Network trouble: keep whatever was found so far.
        }
        Uri? museum;
        try { museum = await MuseumUrlAsync(artwork.Museum, work, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { museum = null; }
        return result with { MuseumWikipediaUrl = museum };
    }

    // MARK: Museum

    /// <summary>The fixed museums of Salon's own sources.</summary>
    internal static readonly IReadOnlyDictionary<string, string> KnownMuseums = new Dictionary<string, string>
    {
        ["The Art Institute of Chicago"] = "Art_Institute_of_Chicago",
        ["Cleveland Museum of Art"] = "Cleveland_Museum_of_Art",
        ["Rijksmuseum, Amsterdam"] = "Rijksmuseum",
        ["The Metropolitan Museum of Art, New York"] = "Metropolitan_Museum_of_Art",
        ["SMK – National Gallery of Denmark, Copenhagen"] = "National_Gallery_of_Denmark",
    };

    private static readonly string[] InstitutionWords = ["museum", "gallery", "collection", "institution", "library"];

    /// <summary>Known museum → the work's own collection on Wikidata, when its name matches →
    /// a search by name for a museum, gallery or collection with exactly that name.</summary>
    internal async Task<Uri?> MuseumUrlAsync(string museum, WBEntity? work, CancellationToken cancellationToken = default)
    {
        if (KnownMuseums.TryGetValue(museum, out var page)) return SourceSupport.Url($"https://en.wikipedia.org/wiki/{page}");
        var names = new HashSet<string> { Normalize(museum), Normalize(MainTitle(museum)) };

        if (work?.ItemIds("P195") is { Count: > 0 } collectionIds)
        {
            var collections = await EntitiesAsync(collectionIds, cancellationToken).ConfigureAwait(false);
            foreach (var id in collectionIds)
            {
                if (collections.GetValueOrDefault(id) is { } collection && names.Overlaps(collection.EnglishTitles().Select(Normalize))
                    && collection.EnglishWikipediaUrl() is { } url) return url;
            }
        }

        foreach (var query in new[] { museum, MainTitle(museum) })
        {
            var hits = (await GetAsync<WBSearch>(new Dictionary<string, string>
            {
                ["action"] = "wbsearchentities", ["format"] = "json", ["language"] = "en", ["uselang"] = "en",
                ["type"] = "item", ["limit"] = "5", ["search"] = query,
            }, cancellationToken).ConfigureAwait(false)).Search;
            var institution = hits.FirstOrDefault(hit =>
            {
                var matched = new[] { hit.Label, hit.Match?.Text }.OfType<string>().Select(Normalize);
                var description = hit.Description?.ToLowerInvariant() ?? "";
                return names.Overlaps(matched) && InstitutionWords.Any(word => description.Contains(word, StringComparison.Ordinal));
            });
            if (institution is not null)
                return (await EntitiesAsync([institution.Id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(institution.Id)?.EnglishWikipediaUrl();
        }
        return null;
    }

    // MARK: Artist

    internal async Task<(string Id, WBEntity Entity)?> FindArtistAsync(string name, string? details, CancellationToken cancellationToken = default)
    {
        if (!IsNamedArtist(name)) return null;
        var hits = (await GetAsync<WBSearch>(new Dictionary<string, string>
        {
            ["action"] = "wbsearchentities", ["format"] = "json", ["language"] = "en", ["uselang"] = "en",
            ["type"] = "item", ["limit"] = "10", ["search"] = name,
        }, cancellationToken).ConfigureAwait(false)).Search.Select(hit => hit.Id).ToList();
        if (hits.Count == 0) return null;
        var found = await EntitiesAsync(hits, cancellationToken).ConfigureAwait(false);
        var people = hits
            .Where(found.ContainsKey)
            .Select(id => (Id: id, Entity: found[id]))
            .Where(p => p.Entity.IsHuman() && p.Entity.IsArtist() && LifeMatches(p.Entity, details))
            .ToList();
        // Without dates to check, a name shared by two artists (Jan Brueghel the Elder
        // and the Younger) can't be told apart: link neither.
        if (Years(details).Count == 0) return people.Count == 1 ? people[0] : null;
        return people.Count > 0 ? people[0] : null;
    }

    /// <summary>Wikidata occupations that make someone "an artist" for linking purposes.</summary>
    internal static readonly IReadOnlySet<string> ArtistOccupations = new HashSet<string>
    {
        "Q1028181", // painter
        "Q483501", // artist
        "Q3391743", // visual artist
        "Q11569986", // printmaker
        "Q15296811", // draftsperson
        "Q329439", // engraver
        "Q10862983", // etcher
        "Q16947657", // lithographer
        "Q1925963", // graphic artist
        "Q644687", // illustrator
        "Q1281618", // sculptor
        "Q33231", // photographer
        "Q42973", // architect
        "Q5322166", // designer
        "Q7541856", // ceramicist
        "Q3303330", // calligrapher
        "Q21550646", // stained-glass artist
    };

    private static readonly string[] UnnamedMarkers =
    [
        "unknown", "anonymous", "workshop", "studio of", "follower", "circle of", "school", "attributed",
        "manner of", "style of", "after ", "copy", "possibly", "probably", " and ", " & ", ";",
    ];

    /// <summary>"Workshop of Rubens", "Unknown", "Rembrandt and pupils": not one person to link.</summary>
    internal static bool IsNamedArtist(string? name)
    {
        if (Text.Clean(name)?.ToLowerInvariant() is not { } lower) return false;
        return !UnnamedMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));
    }

    private static readonly string[] ActiveMarkers = ["active", "fl.", "working", "documented"];

    /// <summary>Do the museum's dates fit this person? "Dutch, 1853–1890" must match birth and death
    /// (within 2 years); "active 1650–1670" must fall within the lifetime. No dates: fits.</summary>
    internal static bool LifeMatches(WBEntity person, string? details)
    {
        var years = Years(details);
        if (years.Count == 0) return true;
        var first = years[0];
        var born = SourceSupport.Int(person.Year("P569"));
        var died = SourceSupport.Int(person.Year("P570"));
        var lower = details?.ToLowerInvariant() ?? "";
        if (ActiveMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal)))
        {
            if (born is null && died is null) return false;
            var from = (born ?? died!.Value - 90) - 2;
            var to = (died ?? born!.Value + 100) + 2;
            return years.All(year => year >= from && year <= to);
        }
        if (born is not { } birth || Math.Abs(first - birth) > 2) return false;
        if (years.Count >= 2)
        {
            if (died is not { } death || Math.Abs(years[1] - death) > 2) return false;
        }
        return true;
    }

    // MARK: Work

    internal async Task<(string Id, WBEntity Entity)?> FindWorkAsync(string title, int? year, string artistId, CancellationToken cancellationToken = default)
    {
        var hits = await SearchWorksAsync(title, artistId, cancellationToken).ConfigureAwait(false);
        var main = MainTitle(title);
        if (hits.Count == 0 && main != title) hits = await SearchWorksAsync(main, artistId, cancellationToken).ConfigureAwait(false);
        if (hits.Count == 0) return null;

        var found = await EntitiesAsync(hits, cancellationToken).ConfigureAwait(false);
        var matches = hits
            .Where(found.ContainsKey)
            .Select(id => (Id: id, Entity: found[id]))
            .Where(m => m.Entity.ItemIds("P170").Contains(artistId) && TitleMatches(title, m.Entity.EnglishTitles()))
            .ToList();
        if (matches.Count == 1) return matches[0];
        // Versions that share one article (Van Gogh's three "Bedroom"s): any of them links right.
        var pages = matches.Select(m => m.Entity.EnglishWikipediaUrl()?.AbsoluteUri).Distinct().ToList();
        if (pages.Count == 1 && pages[0] is not null) return matches[0];
        // Several works by the artist share the title (a copy, or many "Portrait of a Man"):
        // only the year can tell them apart.
        if (year is not { } target) return null;
        var dated = matches.Where(m => SourceSupport.Int(m.Entity.Year("P571")) is { } y && Math.Abs(y - target) <= 5).ToList();
        return dated.Count == 1 ? dated[0] : null;
    }

    private async Task<List<string>> SearchWorksAsync(string title, string artistId, CancellationToken cancellationToken)
    {
        // Drop characters the search treats as operators.
        var text = SearchOperators().Replace(title, " ");
        var result = await GetAsync<WQuerySearch>(new Dictionary<string, string>
        {
            ["action"] = "query", ["format"] = "json", ["list"] = "search", ["srnamespace"] = "0", ["srlimit"] = "20",
            ["srsearch"] = $"{text} haswbstatement:P170={artistId}",
        }, cancellationToken).ConfigureAwait(false);
        return result.Query.Search.Select(hit => hit.Title).ToList();
    }

    /// <summary>The museum's title matches when it, or its part before a comma, colon or
    /// bracket, equals a Wikidata label or alias (or that label's own main part).
    /// "Night Watch, Militia Company of District II…" matches the alias "Night Watch".</summary>
    internal static bool TitleMatches(string title, IEnumerable<string> labels)
    {
        var ours = new HashSet<string> { Normalize(title), Normalize(MainTitle(title)) };
        return labels.Any(label => ours.Overlaps([Normalize(label), Normalize(MainTitle(label))]));
    }

    /// <summary>"Night Watch, Militia Company…" → "Night Watch".</summary>
    internal static string MainTitle(string title)
    {
        var match = TitleCut().Match(title);
        var cut = match.Success ? match.Index : title.Length;
        return Text.Clean(title[..cut]) ?? title;
    }

    private static readonly string[] Articles = ["the ", "a ", "an "];

    /// <summary>Lowercase, no accents or punctuation, no leading article: "The Night-Watch" → "night watch".</summary>
    internal static string Normalize(string text)
    {
        var s = FoldDiacritics(text).ToLowerInvariant();
        s = NonAlphanumerics().Replace(s, " ").Trim(' ', '\t');
        foreach (var article in Articles)
            if (s.StartsWith(article, StringComparison.Ordinal)) s = s[article.Length..];
        return s;
    }

    /// <summary>Foundation's diacritic-insensitive folding: decompose and drop the combining marks.</summary>
    private static string FoldDiacritics(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(c);
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    // MARK: Helpers

    /// <summary>Every 3–4 digit number: "Dutch, Zundert 1853–1890 Auvers" → [1853, 1890].</summary>
    internal static IReadOnlyList<int> Years(string? text) => Text.Years(text);

    internal static int? FirstYear(string? text) => Years(text) is { Count: > 0 } years ? years[0] : null;

    private async Task<Dictionary<string, WBEntity>> EntitiesAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken) =>
        (await GetAsync<WBEntities>(new Dictionary<string, string>
        {
            ["action"] = "wbgetentities", ["format"] = "json", ["ids"] = string.Join("|", ids.Take(50)),
            ["props"] = "labels|aliases|claims|sitelinks", ["languages"] = "en", ["sitefilter"] = "enwiki",
        }, cancellationToken).ConfigureAwait(false)).Entities;

    private Task<T> GetAsync<T>(IReadOnlyDictionary<string, string> query, CancellationToken cancellationToken)
    {
        var request = SalonHttp.Get(SalonHttp.MakeUrl(Api, query)) with { Timeout = Timeout };
        return http.JsonAsync<T>(request, cancellationToken);
    }

    [GeneratedRegex("[\"~*?\\\\]")] private static partial Regex SearchOperators();
    [GeneratedRegex(@"[,:;(\[]| – | — | - ")] private static partial Regex TitleCut();
    [GeneratedRegex(@"[^\p{L}\p{N}]+")] private static partial Regex NonAlphanumerics();
}

internal sealed class WBSearch
{
    internal sealed class MatchInfo
    {
        [JsonPropertyName("text")] public required string Text { get; init; }
    }

    internal sealed class Hit
    {
        [JsonPropertyName("id")] public required string Id { get; init; }
        [JsonPropertyName("label")] public string? Label { get; init; }
        [JsonPropertyName("description")] public string? Description { get; init; }
        [JsonPropertyName("match")] public MatchInfo? Match { get; init; }
    }

    [JsonPropertyName("search")] public required List<Hit> Search { get; init; }
}

internal sealed class WQuerySearch
{
    internal sealed class Hit
    {
        [JsonPropertyName("title")] public required string Title { get; init; }
    }

    internal sealed class QueryResult
    {
        [JsonPropertyName("search")] public required List<Hit> Search { get; init; }
    }

    [JsonPropertyName("query")] public required QueryResult Query { get; init; }
}

/// <summary>The <c>WBEntity</c> extensions of <c>WikipediaLinks.swift</c>.</summary>
internal static class WBEntityLinks
{
    public static bool IsHuman(this WBEntity entity) => entity.ItemIds("P31").Contains("Q5");

    public static bool IsArtist(this WBEntity entity) => entity.ItemIds("P106").Any(WikipediaLinks.ArtistOccupations.Contains);

    /// <summary>"1606–1669", or "born 1950" for the living; null without a birth year.</summary>
    public static string? Lifespan(this WBEntity entity)
    {
        if (entity.Year("P569") is not { } born) return null;
        return entity.Year("P570") is { } died ? $"{born}–{died}" : $"born {born}";
    }

    /// <summary>English label plus English aliases.</summary>
    public static IReadOnlyList<string> EnglishTitles(this WBEntity entity)
    {
        var titles = new List<string>();
        if (entity.EnglishLabel is { } label) titles.Add(label);
        if (entity.Aliases is not null && entity.Aliases.TryGetValue("en", out var aliases)) titles.AddRange(aliases.Select(a => a.Value));
        return titles;
    }

    public static Uri? EnglishWikipediaUrl(this WBEntity entity)
    {
        if (entity.Sitelinks is null || !entity.Sitelinks.TryGetValue("enwiki", out var sitelink)) return null;
        var path = EncodePath(sitelink.Title.Replace(" ", "_", StringComparison.Ordinal));
        return SourceSupport.Url($"https://en.wikipedia.org/wiki/{path}");
    }

    /// <summary><c>addingPercentEncoding(withAllowedCharacters: .urlPathAllowed − "/?")</c>:
    /// ASCII letters, digits and <c>!$&amp;'()*+,-.:;=@_~</c> stay; everything else is %-encoded UTF-8.</summary>
    internal static string EncodePath(string text)
    {
        const string allowed = "!$&'()*+,-.:;=@_~";
        var builder = new StringBuilder(text.Length);
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || allowed.Contains(c))) builder.Append(c);
            else builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }
}
