using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>The Metropolitan Museum of Art Collection API (no key, CC0).
/// Search moved to the paginated <c>v1.1/search</c> on 2026-10-01; objects are still <c>v1/objects/{id}</c>.
/// Port of <c>MetSource.swift</c>.</summary>
public sealed class MetSource(IHttpClient http) : IArtSource
{
    public static readonly SourceId SourceId = new("met");
    private const string Base = "https://collectionapi.metmuseum.org/public/collection";

    public SourceId Id => SourceId;

    public SourceInfo Info { get; } = new()
    {
        Name = "The Metropolitan Museum of Art",
        ShortName = "The Met",
        SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting, ObjectType.Print, ObjectType.Drawing },
        HasQualityFlag = true,
        Credit = "Open Access API · CC0",
        Homepage = new Uri("https://metmuseum.github.io/"),
        Website = new Uri("https://www.metmuseum.org/"),
    };

    public async Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        var mediums = SourceSupport.SupportedSelection(query.ObjectTypes, Info.SupportedTypes).Select(Medium).ToList();
        var medium = SourceSupport.RandomElement(mediums) ?? throw SourceException.NoMatchingWorks();

        var total = (await SearchAsync(medium, query.HighlightsOnly, 0, cancellationToken).ConfigureAwait(false)).Total;
        if (total <= 0) throw SourceException.NoMatchingWorks();

        for (var draw = 0; draw < ArtworkQuery.MaxDraws; draw++)
        {
            var page = await SearchAsync(medium, query.HighlightsOnly, SalonRandom.Index(total), cancellationToken).ConfigureAwait(false);
            if (page.ObjectIds is not { Count: > 0 } ids || query.ExcludedIds.Contains($"met:{ids[0]}")) continue;
            var objectId = ids[0];
            var url = SalonHttp.MakeUrl($"{Base}/v1/objects/{objectId.ToString(CultureInfo.InvariantCulture)}");
            var metObject = await http.JsonAsync<MetObject>(SalonHttp.Get(url), cancellationToken).ConfigureAwait(false);
            if (!metObject.IsPublicDomain || metObject.Artwork is not { } artwork) continue;
            return artwork;
        }
        throw SourceException.NoMatchingWorks();
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) =>
        SearchAsync("Paintings", highlights: true, offset: 0, cancellationToken);

    private Task<MetSearch> SearchAsync(string medium, bool highlights, int offset, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string>
        {
            ["q"] = "*", ["hasImages"] = "true", ["medium"] = medium, ["limit"] = "1",
            ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
        };
        if (highlights) query["isHighlight"] = "true";
        return http.JsonAsync<MetSearch>(SalonHttp.Get(SalonHttp.MakeUrl($"{Base}/v1.1/search", query)), cancellationToken);
    }

    internal static string Medium(ObjectType type) => type switch
    {
        ObjectType.Painting => "Paintings",
        ObjectType.Print => "Prints",
        ObjectType.Drawing => "Drawings",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

internal sealed class MetSearch
{
    [JsonPropertyName("total")] public required int Total { get; init; }
    [JsonPropertyName("objectIDs")] public List<int>? ObjectIds { get; init; }
}

internal sealed partial class MetObject
{
    [JsonPropertyName("objectID")] public required int ObjectId { get; init; }
    [JsonPropertyName("isPublicDomain")] public required bool IsPublicDomain { get; init; }
    [JsonPropertyName("primaryImage")] public string? PrimaryImage { get; init; }
    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("artistDisplayName")] public string? ArtistDisplayName { get; init; }
    [JsonPropertyName("artistDisplayBio")] public string? ArtistDisplayBio { get; init; }
    [JsonPropertyName("objectDate")] public string? ObjectDate { get; init; }
    [JsonPropertyName("medium")] public string? Medium { get; init; }
    [JsonPropertyName("dimensions")] public string? Dimensions { get; init; }
    [JsonPropertyName("objectURL")] public string? ObjectUrl { get; init; }
    [JsonPropertyName("objectWikidata_URL")] public string? ObjectWikidataUrl { get; init; }

    [JsonIgnore]
    public Artwork? Artwork
    {
        get
        {
            if (SourceSupport.Url(Text.Clean(PrimaryImage)) is not { } image) return null;
            return new Artwork
            {
                Id = $"met:{ObjectId.ToString(CultureInfo.InvariantCulture)}",
                SourceId = MetSource.SourceId,
                Title = Text.Clean(Title) ?? "Untitled",
                Artist = Text.Clean(ArtistDisplayName),
                ArtistDetails = Text.Clean(ArtistDisplayBio),
                Date = Text.Clean(ObjectDate),
                Medium = Text.Clean(Medium),
                Dimensions = Metric(Dimensions),
                Museum = "The Metropolitan Museum of Art, New York",
                ObjectUrl = SourceSupport.Url(Text.Clean(ObjectUrl)),
                WikidataId = Text.WikidataId(ObjectWikidataUrl),
                ImageUrl = image,
            };
        }
    }

    /// <summary>The Met writes "28 13/16 × 36 3/4 in. (73.2 × 93.4 cm)"; keep the metric part.</summary>
    internal static string? Metric(string? dimensions)
    {
        if (Text.Clean(dimensions) is not { } text) return null;
        var match = MetricPart().Match(text);
        return match.Success ? match.Value[1..^1] : text;
    }

    [GeneratedRegex(@"\(([^()]*cm)\)")] private static partial Regex MetricPart();
}
