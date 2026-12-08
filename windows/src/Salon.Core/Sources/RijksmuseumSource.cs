using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>Rijksmuseum Data Services (no key). The old key-based API is gone (HTTP 410);
/// the new search is Linked Art with forward-only paging, so we cache the ~5,000
/// painting ids and refresh them monthly. Prints (390k) are too many to cache,
/// so this source offers paintings only, and it has no quality flag.
/// Port of <c>RijksmuseumSource.swift</c>.</summary>
public sealed class RijksmuseumSource : IArtSource
{
    public static readonly SourceId SourceId = new("rijks");
    private static readonly Uri SearchUrl = SalonHttp.MakeUrl(
        "https://data.rijksmuseum.nl/search/collection",
        new Dictionary<string, string> { ["type"] = "painting", ["imageAvailable"] = "true" });
    private const int MaxPages = 200;

    private readonly IHttpClient http;
    private readonly CatalogCache<string> catalog;

    public RijksmuseumSource(IHttpClient http, ICatalogStore store)
    {
        this.http = http;
        catalog = new CatalogCache<string>("rijksmuseum-paintings", store, TimeSpan.FromSeconds(30 * 24 * 3600));
    }

    public SourceId Id => SourceId;

    public SourceInfo Info { get; } = new()
    {
        Name = "Rijksmuseum",
        ShortName = "the Rijksmuseum",
        SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting },
        HasQualityFlag = false,
        Credit = "Data Services · public-domain images",
        Homepage = new Uri("https://data.rijksmuseum.nl/"),
        Website = new Uri("https://www.rijksmuseum.nl/en"),
    };

    public async Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        if (!query.ObjectTypes.Contains(ObjectType.Painting)) throw SourceException.NoMatchingWorks();
        var ids = await catalog.EntriesAsync(() => FetchAllIdsAsync(), cancellationToken: cancellationToken).ConfigureAwait(false);
        var unseen = ids.Where(id => !query.ExcludedIds.Contains(ArtworkId(id)));

        foreach (var objectUrl in SourceSupport.Shuffled(unseen).Take(ArtworkQuery.MaxDraws))
        {
            if (SourceSupport.Url(objectUrl) is not { } url) continue;
            var request = SalonHttp.Get(url, new Dictionary<string, string> { ["Accept"] = "application/ld+json" });
            var linkedArt = await http.JsonAsync<LinkedArtObject>(request, cancellationToken).ConfigureAwait(false);
            if (linkedArt.Artwork(ArtworkId(objectUrl)) is { } artwork) return artwork;
        }
        throw SourceException.NoMatchingWorks();
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) =>
        http.JsonAsync<LinkedArtPage>(SalonHttp.Get(SearchUrl), cancellationToken);

    public async Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await catalog.EntriesAsync(() => FetchAllIdsAsync(), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // try? in Swift: the next pick refreshes again.
        }
    }

    /// <summary>Walks the search pages (100 ids each) to the end.</summary>
    internal async Task<IReadOnlyList<string>> FetchAllIdsAsync(CancellationToken cancellationToken = default)
    {
        var ids = new List<string>();
        Uri? next = SearchUrl;
        var pages = 0;
        while (next is { } url && pages < MaxPages)
        {
            var page = await http.JsonAsync<LinkedArtPage>(SalonHttp.Get(url), cancellationToken).ConfigureAwait(false);
            ids.AddRange(page.OrderedItems.Select(item => item.Id));
            next = page.Next is { } reference ? SourceSupport.Url(reference.Id) : null;
            pages++;
        }
        return ids;
    }

    /// <summary>"https://id.rijksmuseum.nl/200105887" → "rijks:200105887"</summary>
    internal static string ArtworkId(string objectUrl)
    {
        var parts = objectUrl.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return "rijks:" + (parts.Length > 0 ? parts[^1] : objectUrl);
    }
}

internal sealed class LinkedArtPage
{
    internal sealed class Ref
    {
        [JsonPropertyName("id")] public required string Id { get; init; }
    }

    [JsonPropertyName("orderedItems")] public required List<Ref> OrderedItems { get; init; }
    [JsonPropertyName("next")] public Ref? Next { get; init; }
}

/// <summary>Just enough of the Linked Art model to build a wall label.
/// Getty AAT ids used: 300388277 English, 300404670 name, 300048722 description,
/// 300435429 material statement, 300435430 dimensions statement, 300435417 creator.</summary>
internal sealed partial class LinkedArtObject
{
    [JsonPropertyName("identified_by")] public List<LANode>? IdentifiedBy { get; init; }
    [JsonPropertyName("referred_to_by")] public List<LANode>? ReferredToBy { get; init; }
    [JsonPropertyName("subject_of")] public List<LANode>? SubjectOf { get; init; }
    [JsonPropertyName("produced_by")] public LANode? ProducedBy { get; init; }

    public Artwork? Artwork(string id)
    {
        if (ImageUrl is not { } image) return null;
        var objectNumber = IdentifiedBy?.FirstOrDefault(n => n.Type == "Identifier")?.Content;
        return new Artwork
        {
            Id = id,
            SourceId = RijksmuseumSource.SourceId,
            Title = EnglishTitle ?? "Untitled",
            Artist = Creator,
            Date = ProducedBy?.Timespan?.IdentifiedBy?.FirstOrDefault(n => n.IsEnglish)?.Content,
            Medium = Statement(LA.Material) is { } material ? SourceSupport.CapitalizeFirst(material) : null,
            Dimensions = Statement(LA.Dimensions, s => s.Contains("height", StringComparison.Ordinal)),
            Museum = "Rijksmuseum, Amsterdam",
            Summary = EnglishDescription,
            ObjectUrl = objectNumber is null ? null : SourceSupport.Url($"https://www.rijksmuseum.nl/en/collection/{objectNumber}"),
            ImageUrl = image,
        };
    }

    /// <summary>The public-domain IIIF image (iiif.micr.io), full size.</summary>
    private Uri? ImageUrl
    {
        get
        {
            foreach (var subject in SubjectOf ?? [])
            {
                foreach (var carrier in subject.DigitallyCarriedBy ?? [])
                {
                    var licence = string.Concat((carrier.ReferredToBy ?? []).Select(n => n.Content).OfType<string>());
                    if (!licence.Contains("publicdomain", StringComparison.Ordinal)) continue;
                    var point = carrier.AccessPoint?.FirstOrDefault(p => p.Id?.Contains("iiif", StringComparison.Ordinal) == true)?.Id;
                    if (point is not null) return SourceSupport.Url(point);
                }
            }
            return null;
        }
    }

    private LANode? EnglishBriefText => SubjectOf?.FirstOrDefault(n => n.IsEnglish && n.Part is not null);

    private string? EnglishTitle
    {
        get
        {
            // Prefer the curated short title in the English "brief text", then any English name.
            var brief = EnglishBriefText?.Part?.SelectMany(p => p.Part ?? []).FirstOrDefault(n => n.Type == "Name")?.Content;
            return Text.Clean(brief) ?? IdentifiedBy?.FirstOrDefault(n => n.Type == "Name" && n.IsEnglish)?.Content;
        }
    }

    private string? EnglishDescription =>
        Text.Clean(EnglishBriefText?.Part?.FirstOrDefault(n => n.IsClassified(LA.Description))?.Content);

    private string? Creator
    {
        get
        {
            var producers = ProducedBy?.Part ?? (ProducedBy is null ? [] : [ProducedBy]);
            var statements = producers.SelectMany(p => p.ReferredToBy ?? []);
            var name = statements.FirstOrDefault(s => s.IsClassified(LA.Creator) && s.IsEnglish)?.Content;
            // "Henriëtte Ronner (mentioned on object)" → "Henriëtte Ronner"
            return Text.Clean(name is null ? null : TrailingBracket().Replace(name, ""));
        }
    }

    private string? Statement(string aat, Func<string, bool>? match = null) =>
        ReferredToBy?.FirstOrDefault(n => n.IsClassified(aat) && n.IsEnglish && (match?.Invoke(n.Content ?? "") ?? true))?.Content;

    [GeneratedRegex(@"\s*\([^)]*\)$")] private static partial Regex TrailingBracket();
}

/// <summary>Getty AAT ids.</summary>
internal static class LA
{
    public const string English = "300388277";
    public const string Description = "300048722";
    public const string Material = "300435429";
    public const string Dimensions = "300435430";
    public const string Creator = "300435417";
}

/// <summary>A generic Linked Art node; the format nests the same shapes everywhere.</summary>
internal sealed class LANode
{
    internal sealed class Ref
    {
        [JsonPropertyName("id")] public string? Id { get; init; }
    }

    internal sealed class Span
    {
        [JsonPropertyName("identified_by")] public List<LANode>? IdentifiedBy { get; init; }
    }

    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("type")] public string? Type { get; init; }
    [JsonPropertyName("content")] public string? Content { get; init; }
    [JsonPropertyName("classified_as")] public List<Ref>? ClassifiedAs { get; init; }
    [JsonPropertyName("language")] public List<Ref>? Language { get; init; }
    [JsonPropertyName("part")] public List<LANode>? Part { get; init; }
    [JsonPropertyName("referred_to_by")] public List<LANode>? ReferredToBy { get; init; }
    [JsonPropertyName("digitally_carried_by")] public List<LANode>? DigitallyCarriedBy { get; init; }
    [JsonPropertyName("access_point")] public List<Ref>? AccessPoint { get; init; }
    [JsonPropertyName("timespan")] public Span? Timespan { get; init; }

    [JsonIgnore]
    public bool IsEnglish => Language?.Any(r => r.Id?.EndsWith(LA.English, StringComparison.Ordinal) == true) ?? false;

    public bool IsClassified(string aat) => ClassifiedAs?.Any(r => r.Id?.EndsWith(aat, StringComparison.Ordinal) == true) ?? false;
}
