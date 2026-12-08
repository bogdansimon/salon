using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>"The world": famous paintings from any museum, including those with no open API
/// (Louvre, Prado, Uffizi…), via Wikidata + Wikimedia Commons.
///
/// The SPARQL query takes 30–60 s and sometimes fails, so the list is downloaded
/// at most weekly and kept on failure. Picking from it is instant. The quality
/// signal is the number of Wikipedia language editions (sitelinks).
/// Port of <c>WikidataSource.swift</c>.</summary>
public sealed class WikidataSource : IArtSource
{
    public static readonly SourceId SourceId = new("wikidata");

    /// <summary>"Highlights only": a Wikipedia article in at least this many languages (~700 works).</summary>
    internal const int HighlightSitelinks = 15;
    /// <summary>Floor for the whole catalogue (~1,660 works). Lower floors return so many rows
    /// that the query service cuts the response off at its 60 s limit.</summary>
    internal const int CatalogueSitelinks = 10;
    internal static readonly string Sparql = $$"""
        SELECT ?p ?img ?sl WHERE {
          ?p wdt:P31 wd:Q3305213; wdt:P18 ?img; wikibase:sitelinks ?sl .
          FILTER(?sl >= {{CatalogueSitelinks}})
        }
        """;

    private const string WikidataApi = "https://www.wikidata.org/w/api.php";
    private readonly IHttpClient http;
    private readonly CatalogCache<WikidataCatalogEntry> catalog;

    public WikidataSource(IHttpClient http, ICatalogStore store)
    {
        this.http = http;
        catalog = new CatalogCache<WikidataCatalogEntry>("wikidata-paintings", store, TimeSpan.FromSeconds(7 * 24 * 3600));
    }

    public SourceId Id => SourceId;

    public SourceInfo Info { get; } = new()
    {
        Name = "Wikidata & Wikimedia Commons",
        ShortName = "Wikimedia Commons",
        SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting },
        HasQualityFlag = true,
        Credit = "CC0 data · public-domain images",
        Homepage = new Uri("https://www.wikidata.org/"),
        Website = new Uri("https://commons.wikimedia.org/"),
    };

    public async Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        if (!query.ObjectTypes.Contains(ObjectType.Painting)) throw SourceException.NoMatchingWorks();
        var entries = await catalog.EntriesAsync(() => FetchCatalogAsync(), cancellationToken: cancellationToken).ConfigureAwait(false);
        var minimum = query.HighlightsOnly ? HighlightSitelinks : CatalogueSitelinks;
        var candidates = entries.Where(e => e.Sitelinks >= minimum && !query.ExcludedIds.Contains($"wikidata:{e.Id}"));

        foreach (var entry in SourceSupport.Shuffled(candidates).Take(ArtworkQuery.MaxDraws))
        {
            if (await ArtworkAsync(entry, cancellationToken).ConfigureAwait(false) is { } artwork) return artwork;
        }
        throw SourceException.NoMatchingWorks();
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) =>
        http.SendAsync(SalonHttp.Get(SalonHttp.MakeUrl(WikidataApi, new Dictionary<string, string>
        {
            ["action"] = "query", ["meta"] = "siteinfo", ["format"] = "json",
        })), cancellationToken);

    public async Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await catalog.EntriesAsync(() => FetchCatalogAsync(), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // try? in Swift: the next pick refreshes again.
        }
    }

    internal async Task<IReadOnlyList<WikidataCatalogEntry>> FetchCatalogAsync(CancellationToken cancellationToken = default)
    {
        var url = SalonHttp.MakeUrl("https://query.wikidata.org/sparql", new Dictionary<string, string> { ["format"] = "json", ["query"] = Sparql });
        var request = SalonHttp.Get(url) with { Timeout = TimeSpan.FromSeconds(90) };
        var result = await http.JsonAsync<SparqlResult>(request, cancellationToken).ConfigureAwait(false);
        var entries = new List<WikidataCatalogEntry>();
        foreach (var row in result.Results.Bindings)
        {
            if (Text.WikidataId(row.P.Value) is not { } id || SourceSupport.Int(row.Sl.Value) is not { } sitelinks) continue;
            var parts = row.Img.Value.Split("Special:FilePath/");
            if (SourceSupport.RemovingPercentEncoding(parts[^1]) is not { } file) continue;
            entries.Add(new WikidataCatalogEntry { Id = id, ImageFile = file, Sitelinks = sitelinks });
        }
        return entries;
    }

    /// <summary>Entity → labels → Commons image info. Null when the image isn't public domain.</summary>
    internal async Task<Artwork?> ArtworkAsync(WikidataCatalogEntry entry, CancellationToken cancellationToken = default)
    {
        var entities = await http.JsonAsync<WBEntities>(SalonHttp.Get(SalonHttp.MakeUrl(WikidataApi, new Dictionary<string, string>
        {
            ["action"] = "wbgetentities", ["format"] = "json", ["ids"] = entry.Id,
            ["props"] = "labels|claims|sitelinks", ["languages"] = "en", ["sitefilter"] = "enwiki",
        })), cancellationToken).ConfigureAwait(false);
        if (!entities.Entities.TryGetValue(entry.Id, out var entity)) return null;

        var creatorId = entity.ItemId("P170");
        var collectionId = entity.ItemId("P195");
        var materialId = entity.ItemId("P186");
        var labelIds = new[] { creatorId, collectionId, materialId }.OfType<string>().ToList();
        var labels = new Dictionary<string, string>();
        if (labelIds.Count > 0)
        {
            var labelled = await http.JsonAsync<WBEntities>(SalonHttp.Get(SalonHttp.MakeUrl(WikidataApi, new Dictionary<string, string>
            {
                ["action"] = "wbgetentities", ["format"] = "json", ["ids"] = string.Join("|", labelIds),
                ["props"] = "labels", ["languages"] = "en",
            })), cancellationToken).ConfigureAwait(false);
            foreach (var (id, labelledEntity) in labelled.Entities)
                if (labelledEntity.EnglishLabel is { } label) labels[id] = label;
        }

        if (await CommonsImageAsync(entry.ImageFile, cancellationToken).ConfigureAwait(false) is not { } image) return null;
        var enwiki = entity.Sitelinks is { } sitelinks && sitelinks.TryGetValue("enwiki", out var link) ? link.Title : null;
        string? Label(string? id) => id is not null && labels.TryGetValue(id, out var value) ? value : null;
        return new Artwork
        {
            Id = $"wikidata:{entry.Id}",
            SourceId = SourceId,
            Title = entity.EnglishLabel ?? "Untitled",
            Artist = Label(creatorId),
            Date = entity.Year("P571"),
            Medium = Label(materialId) is { } material ? SourceSupport.CapitalizeFirst(material) : null,
            Dimensions = entity.Dimensions,
            Museum = Label(collectionId) ?? "Wikimedia Commons",
            ObjectUrl = SourceSupport.Url(entity.String("P973"))
                ?? (enwiki is null ? null : SourceSupport.Url($"https://en.wikipedia.org/wiki/{enwiki.Replace(" ", "_", StringComparison.Ordinal)}")),
            WikidataId = entry.Id,
            ImageUrl = image.Url,
            ReportedPixelSize = image.Size,
        };
    }

    /// <summary>Commons original, or a ≤4096 px rendition when the original is larger.</summary>
    private async Task<(Uri Url, PixelSize Size)?> CommonsImageAsync(string file, CancellationToken cancellationToken)
    {
        var response = await http.JsonAsync<CommonsQuery>(SalonHttp.Get(SalonHttp.MakeUrl("https://commons.wikimedia.org/w/api.php", new Dictionary<string, string>
        {
            ["action"] = "query", ["format"] = "json", ["prop"] = "imageinfo", ["iiprop"] = "url|size|extmetadata",
            ["iiextmetadatafilter"] = "LicenseShortName", ["iiurlwidth"] = "4096", ["titles"] = $"File:{file}",
        })), cancellationToken).ConfigureAwait(false);
        var page = response.Query.Pages.Values.FirstOrDefault();
        if (page?.ImageInfo is not { Count: > 0 } infos) return null;
        var info = infos[0];
        var licence = info.ExtMetadata?.LicenseShortName?.Value.ToLowerInvariant() ?? "";
        if (!(licence.Contains("public domain", StringComparison.Ordinal) || licence.Contains("cc0", StringComparison.Ordinal)
              || licence.StartsWith("pd", StringComparison.Ordinal))) return null;

        if (SourceSupport.Url(info.ThumbUrl) is { } thumb && info.ThumbWidth is { } w && info.ThumbHeight is { } h && w < info.Width)
            return (thumb, new PixelSize(w, h));
        if (SourceSupport.Url(info.Url) is not { } url) return null;
        return (url, new PixelSize(info.Width, info.Height));
    }
}

/// <summary>One painting in the cached Wikidata list. JSON: <c>{"id","imageFile","sitelinks"}</c>.</summary>
public sealed record WikidataCatalogEntry
{
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("imageFile")] public required string ImageFile { get; init; }
    [JsonPropertyName("sitelinks")] public required int Sitelinks { get; init; }
}

internal sealed class SparqlResult
{
    internal sealed class Row
    {
        [JsonPropertyName("p")] public required Cell P { get; init; }
        [JsonPropertyName("img")] public required Cell Img { get; init; }
        [JsonPropertyName("sl")] public required Cell Sl { get; init; }
    }

    internal sealed class Cell
    {
        [JsonPropertyName("value")] public required string Value { get; init; }
    }

    internal sealed class ResultSet
    {
        [JsonPropertyName("bindings")] public required List<Row> Bindings { get; init; }
    }

    [JsonPropertyName("results")] public required ResultSet Results { get; init; }
}

internal sealed class WBEntities
{
    [JsonPropertyName("entities")] public required Dictionary<string, WBEntity> Entities { get; init; }
}

/// <summary>A Wikidata entity, as much of it as Salon reads. Shared with <c>WikipediaLinks</c> and <c>WikipediaSummary</c>.</summary>
internal sealed class WBEntity
{
    internal sealed class Label
    {
        [JsonPropertyName("value")] public required string Value { get; init; }
    }

    internal sealed class Sitelink
    {
        [JsonPropertyName("title")] public required string Title { get; init; }
    }

    internal sealed class Claim
    {
        internal sealed class Snak
        {
            [JsonPropertyName("datavalue")] public DataValue? DataValue { get; init; }
        }

        [JsonPropertyName("mainsnak")] public required Snak MainSnak { get; init; }
    }

    [JsonPropertyName("labels")] public Dictionary<string, Label>? Labels { get; init; }
    [JsonPropertyName("aliases")] public Dictionary<string, List<Label>>? Aliases { get; init; }
    [JsonPropertyName("claims")] public Dictionary<string, List<Claim>>? Claims { get; init; }
    [JsonPropertyName("sitelinks")] public Dictionary<string, Sitelink>? Sitelinks { get; init; }

    [JsonIgnore]
    public string? EnglishLabel => Labels is not null && Labels.TryGetValue("en", out var label) ? label.Value : null;

    private IEnumerable<DataValue> Values(string property) =>
        Claims is not null && Claims.TryGetValue(property, out var claims)
            ? claims.Select(c => c.MainSnak.DataValue).OfType<DataValue>()
            : [];

    public string? ItemId(string property) => ItemIds(property).FirstOrDefault();

    public IReadOnlyList<string> ItemIds(string property) =>
        Values(property).OfType<DataValue.Item>().Select(item => item.Id).ToList();

    public string? String(string property) => Values(property).OfType<DataValue.Text>().FirstOrDefault()?.Value;

    /// <summary>"+1658-00-00T00:00:00Z" → "1658"</summary>
    public string? Year(string property)
    {
        foreach (var time in Values(property).OfType<DataValue.Time>())
        {
            var rest = time.Value.Length > 0 ? time.Value[1..] : "";
            var dash = rest.IndexOf('-');
            var digits = dash >= 0 ? rest[..dash] : rest;
            if (SourceSupport.Int(digits) is { } year) return year.ToString(CultureInfo.InvariantCulture);
        }
        return null;
    }

    /// <summary>Height (P2048) × width (P2049), when both are in centimetres (Q174728).</summary>
    [JsonIgnore]
    public string? Dimensions
    {
        get
        {
            string? Centimetres(string property)
            {
                foreach (var quantity in Values(property).OfType<DataValue.Quantity>())
                {
                    if (!quantity.Unit.EndsWith("Q174728", StringComparison.Ordinal)) continue;
                    return quantity.Amount.StartsWith('+') ? quantity.Amount[1..] : quantity.Amount;
                }
                return null;
            }
            if (Centimetres("P2048") is not { } h || Centimetres("P2049") is not { } w) return null;
            return $"{h} × {w} cm";
        }
    }
}

/// <summary>A snak's value: <c>.item</c>, <c>.string</c>, <c>.time</c>, <c>.quantity</c> or <c>.other</c>.</summary>
[JsonConverter(typeof(DataValueConverter))]
internal abstract record DataValue
{
    private DataValue() { }

    public sealed record Item(string Id) : DataValue;
    public sealed record Text(string Value) : DataValue;
    public sealed record Time(string Value) : DataValue;
    public sealed record Quantity(string Amount, string Unit) : DataValue;
    public sealed record Other : DataValue;

    /// <summary>Mirrors the Swift <c>init(from:)</c>: <c>type</c> is required; the value's fields are required for known types.</summary>
    private sealed class DataValueConverter : JsonConverter<DataValue>
    {
        public override DataValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException("datavalue is not an object");
            var type = RequiredString(root, "type");
            return type switch
            {
                "wikibase-entityid" => new Item(RequiredString(RequiredObject(root, "value"), "id")),
                "string" => new Text(RequiredString(root, "value")),
                "time" => new Time(RequiredString(RequiredObject(root, "value"), "time")),
                "quantity" => QuantityOf(RequiredObject(root, "value")),
                _ => new Other(),
            };
        }

        private static Quantity QuantityOf(JsonElement value) => new(RequiredString(value, "amount"), RequiredString(value, "unit"));

        private static JsonElement RequiredObject(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
                ? value
                : throw new JsonException($"Expected an object at '{name}'.");

        private static string RequiredString(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!
                : throw new JsonException($"Expected a string at '{name}'.");

        public override void Write(Utf8JsonWriter writer, DataValue value, JsonSerializerOptions options) =>
            throw new NotSupportedException("DataValue is read-only.");
    }
}

internal sealed class CommonsQuery
{
    internal sealed class ExtValue
    {
        [JsonPropertyName("value")] public required string Value { get; init; }
    }

    internal sealed class ExtMetadataInfo
    {
        [JsonPropertyName("LicenseShortName")] public ExtValue? LicenseShortName { get; init; }
    }

    internal sealed class ImageInfoItem
    {
        [JsonPropertyName("url")] public required string Url { get; init; }
        [JsonPropertyName("width")] public required int Width { get; init; }
        [JsonPropertyName("height")] public required int Height { get; init; }
        [JsonPropertyName("thumburl")] public string? ThumbUrl { get; init; }
        [JsonPropertyName("thumbwidth")] public int? ThumbWidth { get; init; }
        [JsonPropertyName("thumbheight")] public int? ThumbHeight { get; init; }
        [JsonPropertyName("extmetadata")] public ExtMetadataInfo? ExtMetadata { get; init; }
    }

    internal sealed class Page
    {
        [JsonPropertyName("imageinfo")] public List<ImageInfoItem>? ImageInfo { get; init; }
    }

    internal sealed class QueryResult
    {
        [JsonPropertyName("pages")] public required Dictionary<string, Page> Pages { get; init; }
    }

    [JsonPropertyName("query")] public required QueryResult Query { get; init; }
}
