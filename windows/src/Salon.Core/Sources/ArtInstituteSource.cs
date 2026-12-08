using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>Art Institute of Chicago API (no key). Images come from its IIIF server, which
/// serves at most 3000 px on the long side and wants an <c>AIC-User-Agent</c> header
/// (without it Cloudflare answers with a challenge page). Port of <c>ArtInstituteSource.swift</c>.</summary>
public sealed class ArtInstituteSource(IHttpClient http) : IArtSource
{
    public static readonly SourceId SourceId = new("aic");
    internal const int MaxIiifLongSide = 3000;
    private static readonly Uri SearchUrl = new("https://api.artic.edu/api/v1/artworks/search");

    private static readonly IReadOnlyDictionary<string, string> Headers = new Dictionary<string, string>
    {
        ["AIC-User-Agent"] = SalonHttp.UserAgent,
        ["Content-Type"] = "application/json",
    };

    public SourceId Id => SourceId;

    public SourceInfo Info { get; } = new()
    {
        Name = "Art Institute of Chicago",
        ShortName = "the Art Institute",
        SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting, ObjectType.Print, ObjectType.Drawing },
        HasQualityFlag = true,
        Credit = "Public API · CC0 public-domain images",
        Homepage = new Uri("https://api.artic.edu/docs/"),
        Website = new Uri("https://www.artic.edu/"),
    };

    public async Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        var types = SourceSupport.SupportedSelection(query.ObjectTypes, Info.SupportedTypes).Select(TypeTitle).ToList();
        if (types.Count == 0) throw SourceException.NoMatchingWorks();

        var total = (await SearchAsync(types, query.HighlightsOnly, 1, cancellationToken).ConfigureAwait(false)).Pagination.Total;
        // The search API stops at 10,000 results.
        var pages = Math.Min(total, 10_000);
        if (pages <= 0) throw SourceException.NoMatchingWorks();

        for (var draw = 0; draw < ArtworkQuery.MaxDraws; draw++)
        {
            var result = await SearchAsync(types, query.HighlightsOnly, SalonRandom.Index(pages) + 1, cancellationToken).ConfigureAwait(false);
            if (result.Data.Count == 0) continue;
            var item = result.Data[0];
            if (query.ExcludedIds.Contains($"aic:{item.Id.ToString(CultureInfo.InvariantCulture)}")) continue;
            if (item.Artwork is { } artwork) return artwork;
        }
        throw SourceException.NoMatchingWorks();
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) =>
        SearchAsync(["Painting"], highlights: true, page: 1, cancellationToken);

    private Task<AicSearch> SearchAsync(IReadOnlyList<string> types, bool highlights, int page, CancellationToken cancellationToken)
    {
        var filters = new JsonArray
        {
            new JsonObject { ["term"] = new JsonObject { ["is_public_domain"] = true } },
            new JsonObject { ["terms"] = new JsonObject { ["artwork_type_title.keyword"] = new JsonArray([.. types.Select(t => JsonValue.Create(t))]) } },
            new JsonObject { ["exists"] = new JsonObject { ["field"] = "image_id" } },
        };
        if (highlights) filters.Add(new JsonObject { ["term"] = new JsonObject { ["is_boosted"] = true } });
        var body = new JsonObject
        {
            ["query"] = new JsonObject { ["bool"] = new JsonObject { ["filter"] = filters } },
            ["limit"] = 1,
            ["page"] = page,
            ["fields"] = new JsonArray(
                "id", "title", "artist_display", "date_display", "medium_display", "dimensions",
                "image_id", "thumbnail", "description", "short_description", "is_public_domain"),
        };
        var request = new HttpRequest(SearchUrl)
        {
            Method = HttpMethod.Post,
            Body = System.Text.Encoding.UTF8.GetBytes(body.ToJsonString()),
            Headers = Headers,
        };
        return http.JsonAsync<AicSearch>(request, cancellationToken);
    }

    internal static string TypeTitle(ObjectType type) => type switch
    {
        ObjectType.Painting => "Painting",
        ObjectType.Print => "Print",
        ObjectType.Drawing => "Drawing and Watercolor",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

internal sealed class AicSearch
{
    internal sealed class PaginationInfo
    {
        [JsonPropertyName("total")] public required int Total { get; init; }
    }

    [JsonPropertyName("pagination")] public required PaginationInfo Pagination { get; init; }
    [JsonPropertyName("data")] public required List<AicArtwork> Data { get; init; }
}

internal sealed class AicArtwork
{
    internal sealed class ThumbnailInfo
    {
        [JsonPropertyName("width")] public int? Width { get; init; }
        [JsonPropertyName("height")] public int? Height { get; init; }
    }

    [JsonPropertyName("id")] public required int Id { get; init; }
    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("artist_display")] public string? ArtistDisplay { get; init; }
    [JsonPropertyName("date_display")] public string? DateDisplay { get; init; }
    [JsonPropertyName("medium_display")] public string? MediumDisplay { get; init; }
    [JsonPropertyName("dimensions")] public string? Dimensions { get; init; }
    [JsonPropertyName("image_id")] public string? ImageId { get; init; }
    [JsonPropertyName("thumbnail")] public ThumbnailInfo? Thumbnail { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("short_description")] public string? ShortDescription { get; init; }
    [JsonPropertyName("is_public_domain")] public bool? IsPublicDomain { get; init; }

    [JsonIgnore]
    public Artwork? Artwork
    {
        get
        {
            if (IsPublicDomain != true || ImageId is not { } imageId
                || Thumbnail?.Width is not { } width || Thumbnail?.Height is not { } height) return null;
            var size = ServedSize(width, height);
            var sizeSpec = width >= height
                ? $"{size.Width.ToString(CultureInfo.InvariantCulture)},"
                : $",{size.Height.ToString(CultureInfo.InvariantCulture)}";
            var (artist, details) = Text.SplitArtist(ArtistDisplay);
            var id = Id.ToString(CultureInfo.InvariantCulture);
            return new Artwork
            {
                Id = $"aic:{id}",
                SourceId = ArtInstituteSource.SourceId,
                Title = Text.Clean(Title) ?? "Untitled",
                Artist = artist,
                ArtistDetails = details,
                Date = Text.Clean(DateDisplay),
                Medium = Text.Clean(MediumDisplay),
                Dimensions = Unframed(Dimensions),
                Museum = "The Art Institute of Chicago",
                Summary = Text.Plain(Description) ?? Text.Plain(ShortDescription),
                ObjectUrl = SourceSupport.Url($"https://www.artic.edu/artworks/{id}"),
                ImageUrl = new Uri($"https://www.artic.edu/iiif/2/{imageId}/full/{sizeSpec}/0/default.jpg"),
                ImageRequestHeaders = new Dictionary<string, string> { ["AIC-User-Agent"] = SalonHttp.UserAgent },
                ReportedPixelSize = size,
            };
        }
    }

    /// <summary>The size the IIIF server will actually hand out: the original, capped at 3000 px long side.</summary>
    internal static PixelSize ServedSize(int width, int height)
    {
        const int cap = ArtInstituteSource.MaxIiifLongSide;
        var longSide = Math.Max(width, height);
        if (longSide <= cap) return new PixelSize(width, height);
        var scale = (double)cap / longSide;
        return new PixelSize(SourceSupport.Round(width * scale), SourceSupport.Round(height * scale));
    }

    /// <summary>"73.6 × 92.3 cm (29 × 36 5/8 in.); Framed: …" → "73.6 × 92.3 cm"</summary>
    internal static string? Unframed(string? dimensions)
    {
        if (Text.Clean(dimensions) is not { } text) return null;
        var first = text.Split(';')[0];
        return Text.Clean(first.Split(" (")[0]);
    }
}
