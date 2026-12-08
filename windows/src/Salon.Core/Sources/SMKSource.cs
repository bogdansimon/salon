using System.Globalization;
using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>SMK – National Gallery of Denmark (no key, public domain). No highlight flag;
/// with "highlights only" on we use "has been in an exhibition" as a stand-in.
/// Port of <c>SMKSource.swift</c>.</summary>
public sealed class SMKSource(IHttpClient http) : IArtSource
{
    public static readonly SourceId SourceId = new("smk");
    private const string Base = "https://api.smk.dk/api/v1/art/search/";
    /// <summary>Results fetched per random draw, so the exhibition filter has something to choose from.</summary>
    private const int Batch = 10;

    public SourceId Id => SourceId;

    public SourceInfo Info { get; } = new()
    {
        Name = "SMK – National Gallery of Denmark",
        ShortName = "SMK",
        SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting, ObjectType.Print, ObjectType.Drawing },
        HasQualityFlag = false,
        Credit = "Open API · public-domain images",
        Homepage = new Uri("https://open.smk.dk/en"),
        Website = new Uri("https://www.smk.dk/en/"),
    };

    public async Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        var types = SourceSupport.SupportedSelection(query.ObjectTypes, Info.SupportedTypes).Select(t => t.RawValue()).ToList();
        var type = SourceSupport.RandomElement(types) ?? throw SourceException.NoMatchingWorks();

        var total = (await SearchAsync(type, 0, 0, cancellationToken).ConfigureAwait(false)).Found;
        if (total <= 0) throw SourceException.NoMatchingWorks();

        for (var draw = 0; draw < ArtworkQuery.MaxDraws; draw++)
        {
            var page = await SearchAsync(type, SalonRandom.Index(Math.Max(total - Batch, 1)), Batch, cancellationToken).ConfigureAwait(false);
            var candidates = (page.Items ?? []).Where(item =>
                !query.ExcludedIds.Contains($"smk:{item.ObjectNumber}") && (!query.HighlightsOnly || item.HasExhibitionHistory));
            if (SourceSupport.Shuffled(candidates).Select(item => item.Artwork).FirstOrDefault(a => a is not null) is { } artwork)
                return artwork;
        }
        throw SourceException.NoMatchingWorks();
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) =>
        SearchAsync("painting", offset: 0, rows: 0, cancellationToken);

    private Task<SmkSearch> SearchAsync(string type, int offset, int rows, CancellationToken cancellationToken)
    {
        var filters = $"[has_image:true],[public_domain:true],[object_names:{type}]";
        var url = SalonHttp.MakeUrl(Base, new Dictionary<string, string>
        {
            ["keys"] = "*", ["filters"] = filters, ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
            ["rows"] = rows.ToString(CultureInfo.InvariantCulture), ["lang"] = "en",
        });
        return http.JsonAsync<SmkSearch>(SalonHttp.Get(url), cancellationToken);
    }
}

internal sealed class SmkSearch
{
    [JsonPropertyName("found")] public required int Found { get; init; }
    [JsonPropertyName("items")] public List<SmkItem>? Items { get; init; }
}

internal sealed class SmkItem
{
    internal sealed class Title
    {
        [JsonPropertyName("title")] public string? Text { get; init; }
    }

    internal sealed class Production
    {
        [JsonPropertyName("creator_forename")] public string? CreatorForename { get; init; }
        [JsonPropertyName("creator_surname")] public string? CreatorSurname { get; init; }
        [JsonPropertyName("creator")] public string? Creator { get; init; }
        [JsonPropertyName("creator_nationality")] public string? CreatorNationality { get; init; }
        [JsonPropertyName("creator_date_of_birth")] public string? CreatorDateOfBirth { get; init; }
        [JsonPropertyName("creator_date_of_death")] public string? CreatorDateOfDeath { get; init; }
    }

    internal sealed class ProductionDate
    {
        [JsonPropertyName("period")] public string? Period { get; init; }
    }

    internal sealed class Dimension
    {
        [JsonPropertyName("type")] public string? Type { get; init; }
        [JsonPropertyName("value")] public string? Value { get; init; }
        [JsonPropertyName("unit")] public string? Unit { get; init; }
        [JsonPropertyName("part")] public string? Part { get; init; }
    }

    internal sealed class Exhibition
    {
        [JsonPropertyName("exhibition")] public string? Name { get; init; }
    }

    /// <summary>Long side requested from SMK's IIIF server: enough for 5K, and ~3× faster than the native original.</summary>
    internal const int MaxLongSide = 5120;

    [JsonPropertyName("object_number")] public required string ObjectNumber { get; init; }
    [JsonPropertyName("titles")] public List<Title>? Titles { get; init; }
    [JsonPropertyName("production")] public List<Production>? Productions { get; init; }
    [JsonPropertyName("production_date")] public List<ProductionDate>? ProductionDates { get; init; }
    [JsonPropertyName("techniques")] public List<string>? Techniques { get; init; }
    [JsonPropertyName("dimensions")] public List<Dimension>? Dimensions { get; init; }
    [JsonPropertyName("exhibitions")] public List<Exhibition>? Exhibitions { get; init; }
    [JsonPropertyName("frontend_url")] public string? FrontendUrl { get; init; }
    [JsonPropertyName("image_native")] public string? ImageNative { get; init; }
    [JsonPropertyName("image_iiif_id")] public string? ImageIiifId { get; init; }
    [JsonPropertyName("image_width")] public int? ImageWidth { get; init; }
    [JsonPropertyName("image_height")] public int? ImageHeight { get; init; }
    [JsonPropertyName("public_domain")] public bool? PublicDomain { get; init; }

    [JsonIgnore] public bool HasExhibitionHistory => (Exhibitions ?? []).Count > 0;

    [JsonIgnore]
    public Artwork? Artwork
    {
        get
        {
            if (PublicDomain != true || ImageAndSize is not { } imageAndSize) return null;
            var (image, size) = imageAndSize;
            var maker = Productions is { Count: > 0 } makers ? makers[0] : null;
            return new Artwork
            {
                Id = $"smk:{ObjectNumber}",
                SourceId = SMKSource.SourceId,
                Title = Text.Clean(Titles is { Count: > 0 } titles ? titles[0].Text : null) ?? "Untitled",
                Artist = maker is null ? null : Name(maker),
                ArtistDetails = maker is null ? null : Details(maker),
                Date = Text.Clean(ProductionDates is { Count: > 0 } dates ? dates[0].Period : null),
                Medium = Text.Clean(Techniques is { Count: > 0 } techniques ? techniques[0] : null),
                Dimensions = NetDimensions,
                Museum = "SMK – National Gallery of Denmark, Copenhagen",
                ObjectUrl = SourceSupport.Url(FrontendUrl),
                ImageUrl = image,
                ReportedPixelSize = size,
            };
        }
    }

    /// <summary>IIIF capped at <see cref="MaxLongSide"/> when available, else the native file.</summary>
    private (Uri Url, PixelSize? Size)? ImageAndSize
    {
        get
        {
            PixelSize? native = ImageWidth is { } w && ImageHeight is { } h ? new PixelSize(w, h) : null;
            if (Text.Clean(ImageIiifId) is { } iiif && native is { } size && size.LongSide > MaxLongSide
                && SourceSupport.Url($"{iiif}/full/!{MaxLongSide},{MaxLongSide}/0/default.jpg") is { } url)
            {
                var scale = (double)MaxLongSide / size.LongSide;
                return (url, new PixelSize(SourceSupport.Round(size.Width * scale), SourceSupport.Round(size.Height * scale)));
            }
            return SourceSupport.Url(ImageNative) is { } nativeUrl ? (nativeUrl, native) : null;
        }
    }

    /// <summary>"Kristian Zahrtmann" from forename + surname; falls back to "Surname, Forename".</summary>
    internal static string? Name(Production maker)
    {
        if (Text.Clean(maker.CreatorForename) is { } fore && Text.Clean(maker.CreatorSurname) is { } sur) return $"{fore} {sur}";
        return Text.Clean(maker.Creator);
    }

    /// <summary>"Danish, 1843–1917"</summary>
    internal static string? Details(Production maker)
    {
        var born = maker.CreatorDateOfBirth is { } b ? SourceSupport.Prefix(b, 4) : null;
        var died = maker.CreatorDateOfDeath is { } d ? SourceSupport.Prefix(d, 4) : null;
        var years = born is null ? null : died is null ? $"born {born}" : $"{born}–{died}";
        var parts = new[] { Text.Clean(maker.CreatorNationality), years }.OfType<string>().ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>Unframed ("Netto") height × width in cm.</summary>
    private string? NetDimensions
    {
        get
        {
            var net = (Dimensions ?? []).Where(d => d.Part == "Netto" || d.Part is null).ToList();
            if (net.FirstOrDefault(d => d.Type == "height")?.Value is not { } h
                || net.FirstOrDefault(d => d.Type == "width")?.Value is not { } w) return null;
            return $"{h} × {w} cm";
        }
    }
}
