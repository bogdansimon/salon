using System.Text.Json.Serialization;
using Salon.Core.Sources;

namespace Salon.Core.Models;

/// <summary>One work of art as Salon knows it, normalised across every source.
/// Port of <c>SalonCore/Models/Artwork.swift</c>. JSON names match the Swift property names.</summary>
public sealed record Artwork
{
    /// <summary>Globally unique: "&lt;source&gt;:&lt;source-specific id&gt;", e.g. "met:436535".</summary>
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("sourceID")] public required SourceId SourceId { get; init; }
    [JsonPropertyName("title")] public required string Title { get; init; }
    [JsonPropertyName("artist")] public string? Artist { get; init; }
    /// <summary>Nationality and life dates, e.g. "Dutch, 1632–1675".</summary>
    [JsonPropertyName("artistDetails")] public string? ArtistDetails { get; init; }
    [JsonPropertyName("date")] public string? Date { get; init; }
    [JsonPropertyName("medium")] public string? Medium { get; init; }
    [JsonPropertyName("dimensions")] public string? Dimensions { get; init; }
    /// <summary>The holding museum, e.g. "Rijksmuseum, Amsterdam".</summary>
    [JsonPropertyName("museum")] public required string Museum { get; init; }
    /// <summary>Description / "did you know" text, plain text.</summary>
    [JsonPropertyName("summary")] public string? Summary { get; init; }
    /// <summary>Where <see cref="Summary"/> came from when it is not the museum itself (e.g. "Wikipedia").</summary>
    [JsonPropertyName("summaryCredit")] public string? SummaryCredit { get; init; }
    /// <summary>The page <see cref="Summary"/> was taken from, when it came from elsewhere.</summary>
    [JsonPropertyName("summaryURL")] public Uri? SummaryUrl { get; init; }
    [JsonPropertyName("objectURL")] public Uri? ObjectUrl { get; init; }
    /// <summary>Wikidata Q-id, e.g. "Q18689458".</summary>
    [JsonPropertyName("wikidataID")] public string? WikidataId { get; init; }
    /// <summary>English Wikipedia pages for the artist and the work, when a checked match exists.</summary>
    [JsonPropertyName("artistWikipediaURL")] public Uri? ArtistWikipediaUrl { get; init; }
    [JsonPropertyName("titleWikipediaURL")] public Uri? TitleWikipediaUrl { get; init; }
    [JsonPropertyName("museumWikipediaURL")] public Uri? MuseumWikipediaUrl { get; init; }
    [JsonPropertyName("imageURL")] public required Uri ImageUrl { get; init; }
    /// <summary>Extra headers some image hosts require (e.g. the Art Institute's AIC-User-Agent).</summary>
    [JsonPropertyName("imageRequestHeaders")] public IReadOnlyDictionary<string, string>? ImageRequestHeaders { get; init; }
    /// <summary>Pixel size reported by the source before download, when it knows it.</summary>
    [JsonPropertyName("reportedPixelSize")] public PixelSize? ReportedPixelSize { get; init; }

    // Records compare dictionaries by reference; compare the way Swift's Hashable does.
    public bool Equals(Artwork? other) =>
        other is not null && Id == other.Id && SourceId == other.SourceId && Title == other.Title && Artist == other.Artist
        && ArtistDetails == other.ArtistDetails && Date == other.Date && Medium == other.Medium && Dimensions == other.Dimensions
        && Museum == other.Museum && Summary == other.Summary && SummaryCredit == other.SummaryCredit
        && SummaryUrl == other.SummaryUrl && ObjectUrl == other.ObjectUrl && WikidataId == other.WikidataId
        && ArtistWikipediaUrl == other.ArtistWikipediaUrl && TitleWikipediaUrl == other.TitleWikipediaUrl
        && MuseumWikipediaUrl == other.MuseumWikipediaUrl && ImageUrl == other.ImageUrl
        && ReportedPixelSize == other.ReportedPixelSize
        && HeadersEqual(ImageRequestHeaders, other.ImageRequestHeaders);

    public override int GetHashCode() => HashCode.Combine(Id, Title, ImageUrl);

    private static bool HeadersEqual(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b) =>
        a is null ? b is null : b is not null && a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
}

/// <summary>A pixel size. JSON: <c>{"height":…,"width":…}</c>.</summary>
public readonly record struct PixelSize(
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height)
{
    [JsonIgnore] public int LongSide => Math.Max(Width, Height);
    [JsonIgnore] public double AspectRatio => Height == 0 ? 0 : (double)Width / Height;
    public override string ToString() => $"{Width}×{Height}";
}

/// <summary>The kinds of object a person can ask for in Settings › Artwork. Raw values: painting, print, drawing.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ObjectType>))]
public enum ObjectType
{
    [JsonStringEnumMemberName("painting")] Painting,
    [JsonStringEnumMemberName("print")] Print,
    [JsonStringEnumMemberName("drawing")] Drawing,
}

public static class ObjectTypeExtensions
{
    /// <summary>The Swift raw value ("painting", "print", "drawing").</summary>
    public static string RawValue(this ObjectType type) => type switch
    {
        ObjectType.Painting => "painting",
        ObjectType.Print => "print",
        ObjectType.Drawing => "drawing",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static string DisplayName(this ObjectType type) => type switch
    {
        ObjectType.Painting => "Paintings",
        ObjectType.Print => "Prints",
        ObjectType.Drawing => "Drawings",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static ObjectType? FromRawValue(string? raw) => raw switch
    {
        "painting" => ObjectType.Painting,
        "print" => ObjectType.Print,
        "drawing" => ObjectType.Drawing,
        _ => null,
    };
}
