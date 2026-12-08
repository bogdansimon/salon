using System.Globalization;
using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>Cleveland Museum of Art Open Access API (no key, CC0). Uses the "print" JPEG
/// (about 3400 px); the "full" rendition is a ~500 MB TIFF. Port of <c>ClevelandSource.swift</c>.</summary>
public sealed class ClevelandSource(IHttpClient http) : IArtSource
{
    public static readonly SourceId SourceId = new("cma");
    private const string Base = "https://openaccess-api.clevelandart.org/api/artworks/";

    public SourceId Id => SourceId;

    public SourceInfo Info { get; } = new()
    {
        Name = "Cleveland Museum of Art",
        ShortName = "Cleveland",
        SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting, ObjectType.Print, ObjectType.Drawing },
        HasQualityFlag = true,
        Credit = "Open Access API · CC0",
        Homepage = new Uri("https://openaccess-api.clevelandart.org/"),
        Website = new Uri("https://www.clevelandart.org/"),
    };

    public async Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        var types = SourceSupport.SupportedSelection(query.ObjectTypes, Info.SupportedTypes).Select(TypeName).ToList();
        var type = SourceSupport.RandomElement(types) ?? throw SourceException.NoMatchingWorks();

        var total = (await SearchAsync(type, query.HighlightsOnly, 0, cancellationToken).ConfigureAwait(false)).Info.Total;
        if (total <= 0) throw SourceException.NoMatchingWorks();

        for (var draw = 0; draw < ArtworkQuery.MaxDraws; draw++)
        {
            var result = await SearchAsync(type, query.HighlightsOnly, SalonRandom.Index(total), cancellationToken).ConfigureAwait(false);
            if (result.Data.Count == 0) continue;
            var item = result.Data[0];
            if (query.ExcludedIds.Contains($"cma:{item.Id.ToString(CultureInfo.InvariantCulture)}")) continue;
            if (item.Artwork is { } artwork) return artwork;
        }
        throw SourceException.NoMatchingWorks();
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) =>
        SearchAsync("Painting", highlights: true, skip: 0, cancellationToken);

    private Task<CmaSearch> SearchAsync(string type, bool highlights, int skip, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string>
        {
            ["type"] = type, ["cc0"] = "1", ["has_image"] = "1", ["limit"] = "1",
            ["skip"] = skip.ToString(CultureInfo.InvariantCulture),
        };
        if (highlights) query["highlight"] = "1";
        return http.JsonAsync<CmaSearch>(SalonHttp.Get(SalonHttp.MakeUrl(Base, query)), cancellationToken);
    }

    internal static string TypeName(ObjectType type) => type switch
    {
        ObjectType.Painting => "Painting",
        ObjectType.Print => "Print",
        ObjectType.Drawing => "Drawing",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

internal sealed class CmaSearch
{
    internal sealed class SearchInfo
    {
        [JsonPropertyName("total")] public required int Total { get; init; }
    }

    [JsonPropertyName("info")] public required SearchInfo Info { get; init; }
    [JsonPropertyName("data")] public required List<CmaArtwork> Data { get; init; }
}

internal sealed class CmaArtwork
{
    internal sealed class Creator
    {
        [JsonPropertyName("description")] public string? Description { get; init; }
    }

    internal sealed class Image
    {
        [JsonPropertyName("url")] public string? Url { get; init; }
        [JsonPropertyName("width")] public string? Width { get; init; }
        [JsonPropertyName("height")] public string? Height { get; init; }
    }

    internal sealed class ImageSet
    {
        [JsonPropertyName("print")] public Image? Print { get; init; }
        [JsonPropertyName("web")] public Image? Web { get; init; }
    }

    [JsonPropertyName("id")] public required int Id { get; init; }
    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("creation_date")] public string? CreationDate { get; init; }
    [JsonPropertyName("technique")] public string? Technique { get; init; }
    [JsonPropertyName("measurements")] public string? Measurements { get; init; }
    [JsonPropertyName("url")] public string? Url { get; init; }
    [JsonPropertyName("wikidata_id")] public string? WikidataId { get; init; }
    [JsonPropertyName("did_you_know")] public string? DidYouKnow { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("share_license_status")] public string? ShareLicenseStatus { get; init; }
    [JsonPropertyName("creators")] public List<Creator>? Creators { get; init; }
    [JsonPropertyName("images")] public ImageSet? Images { get; init; }

    [JsonIgnore]
    public Artwork? Artwork
    {
        get
        {
            if (ShareLicenseStatus != "CC0" || Images?.Print is not { } image
                || SourceSupport.Url(image.Url) is not { } imageUrl) return null;
            var (artist, details) = Text.SplitArtist(Creators is { Count: > 0 } creators ? creators[0].Description : null);
            PixelSize? size = SourceSupport.Int(image.Width ?? "") is { } w && SourceSupport.Int(image.Height ?? "") is { } h
                ? new PixelSize(w, h)
                : null;
            return new Artwork
            {
                Id = $"cma:{Id.ToString(CultureInfo.InvariantCulture)}",
                SourceId = ClevelandSource.SourceId,
                Title = Text.Clean(Title) ?? "Untitled",
                Artist = artist,
                ArtistDetails = details,
                Date = Text.Clean(CreationDate),
                Medium = Text.Clean(Technique) is { } technique ? SourceSupport.CapitalizeFirst(technique) : null,
                Dimensions = Unframed(Measurements),
                Museum = "Cleveland Museum of Art",
                Summary = Text.Plain(DidYouKnow) ?? Text.Plain(Description),
                ObjectUrl = SourceSupport.Url(Text.Clean(Url)),
                WikidataId = Text.WikidataId(WikidataId),
                ImageUrl = imageUrl,
                ReportedPixelSize = size,
            };
        }
    }

    /// <summary>"Framed: … ; Unframed: 99 x 79.8 cm (39 x …)" → "99 × 79.8 cm"</summary>
    internal static string? Unframed(string? measurements)
    {
        if (Text.Clean(measurements) is not { } text) return null;
        var parts = text.Split(';');
        var part = parts.Select(SourceSupport.TrimSpaces).FirstOrDefault(p => p.StartsWith("Unframed:", StringComparison.Ordinal))
            ?? parts[0];
        var value = part.Replace("Unframed:", "", StringComparison.Ordinal).Split(" (")[0];
        return Text.Clean(value)?.Replace(" x ", " × ", StringComparison.Ordinal);
    }
}
