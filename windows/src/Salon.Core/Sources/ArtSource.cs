using System.Text.Json;
using System.Text.Json.Serialization;
using Salon.Core.Models;

namespace Salon.Core.Sources;

/// <summary>Identifies a source ("met", "aic", …). Port of <c>SourceID</c> in <c>ArtSource.swift</c>.
/// Serialises as a plain string, also as a dictionary key.</summary>
[JsonConverter(typeof(SourceIdJsonConverter))]
public readonly record struct SourceId(string RawValue) : IComparable<SourceId>
{
    public int CompareTo(SourceId other) => string.CompareOrdinal(RawValue, other.RawValue);
    public override string ToString() => RawValue;
    public static implicit operator SourceId(string raw) => new(raw);
}

public sealed class SourceIdJsonConverter : JsonConverter<SourceId>
{
    public override SourceId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? throw new JsonException("Expected a source id string."));
    public override void Write(Utf8JsonWriter writer, SourceId value, JsonSerializerOptions options) => writer.WriteStringValue(value.RawValue);
    public override SourceId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? throw new JsonException("Expected a source id key."));
    public override void WriteAsPropertyName(Utf8JsonWriter writer, SourceId value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value.RawValue);
}

/// <summary>Static facts about a source, shown in Settings and About.</summary>
public sealed record SourceInfo
{
    public required string Name { get; init; }
    /// <summary>Shown on the card while loading: "Fetching from The Met".</summary>
    public required string ShortName { get; init; }
    public required IReadOnlySet<ObjectType> SupportedTypes { get; init; }
    /// <summary>True when the source has a real quality flag ("highlight", "boosted"…).</summary>
    public required bool HasQualityFlag { get; init; }
    public bool RequiresApiKey { get; init; }
    public string? ApiKeyHelp { get; init; }
    public required string Credit { get; init; }
    /// <summary>The API's documentation.</summary>
    public required Uri Homepage { get; init; }
    /// <summary>The museum's own website, linked from Settings › Sources.</summary>
    public required Uri Website { get; init; }
    public bool EnabledByDefault { get; init; } = true;
}

/// <summary>What the picker asks a source for.</summary>
public sealed record ArtworkQuery
{
    /// <summary>How many random draws a source makes before giving up on finding an unseen work.</summary>
    public const int MaxDraws = 6;

    public required IReadOnlySet<ObjectType> ObjectTypes { get; init; }
    public required bool HighlightsOnly { get; init; }
    /// <summary>Ids already shown; a source must not return one of these.</summary>
    public IReadOnlySet<string> ExcludedIds { get; init; } = new HashSet<string>();
    public string? ApiKey { get; init; }
}

/// <summary>One museum (or aggregator). Port of the <c>ArtSource</c> protocol.
/// Adding a source = one new file implementing this, plus one line in <c>SourceRegistry</c>.</summary>
public interface IArtSource
{
    SourceId Id { get; }
    SourceInfo Info { get; }

    /// <summary>A random, public-domain, not-yet-shown work matching the query.
    /// Image size is verified later by the picker after download.</summary>
    Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default);

    /// <summary>A cheap call proving the API answers.</summary>
    Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default);

    /// <summary>Prepares slow resources (e.g. downloads a catalogue) in the background, so a pick never waits on them.</summary>
    Task WarmUpAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>The cases of Swift's <c>SourceError</c>.</summary>
public enum SourceErrorKind
{
    BadResponse,
    Http,
    Decoding,
    MissingApiKey,
    NoMatchingWorks,
    NotPublicDomain,
    ImageTooSmall,
    UnsuitableShape,
    UnsupportedImage,
    AllSourcesFailed,
}

/// <summary>Port of <c>SourceError</c>. <see cref="Exception.Message"/> is Swift's <c>errorDescription</c>.</summary>
public sealed class SourceException : Exception
{
    public SourceErrorKind Kind { get; }
    /// <summary>The HTTP status, for <see cref="SourceErrorKind.Http"/>.</summary>
    public int Status { get; }
    /// <summary>The image size, for <see cref="SourceErrorKind.ImageTooSmall"/> and <see cref="SourceErrorKind.UnsuitableShape"/>.</summary>
    public PixelSize Size { get; }
    /// <summary>The decoding detail or the last error of <see cref="SourceErrorKind.AllSourcesFailed"/>.</summary>
    public string? Detail { get; }

    private SourceException(SourceErrorKind kind, int status = 0, PixelSize size = default, string? detail = null, Exception? inner = null)
        : base(Describe(kind, status, size, detail), inner)
    {
        Kind = kind;
        Status = status;
        Size = size;
        Detail = detail;
    }

    public static SourceException BadResponse() => new(SourceErrorKind.BadResponse);
    public static SourceException HttpStatus(int status) => new(SourceErrorKind.Http, status: status);
    public static SourceException Decoding(string detail, Exception? inner = null) => new(SourceErrorKind.Decoding, detail: detail, inner: inner);
    public static SourceException MissingApiKey() => new(SourceErrorKind.MissingApiKey);
    public static SourceException NoMatchingWorks() => new(SourceErrorKind.NoMatchingWorks);
    public static SourceException NotPublicDomain() => new(SourceErrorKind.NotPublicDomain);
    public static SourceException ImageTooSmall(PixelSize size) => new(SourceErrorKind.ImageTooSmall, size: size);
    public static SourceException UnsuitableShape(PixelSize size) => new(SourceErrorKind.UnsuitableShape, size: size);
    public static SourceException UnsupportedImage() => new(SourceErrorKind.UnsupportedImage);
    public static SourceException AllSourcesFailed(string lastError) => new(SourceErrorKind.AllSourcesFailed, detail: lastError);

    /// <summary>The work can't be used (too small, odd shape), but the source itself is fine.</summary>
    public bool IsWorkUnsuitable => Kind is SourceErrorKind.ImageTooSmall or SourceErrorKind.UnsuitableShape;

    private static string Describe(SourceErrorKind kind, int status, PixelSize size, string? detail) => kind switch
    {
        SourceErrorKind.BadResponse => "The server sent an unexpected response.",
        SourceErrorKind.Http when status is 401 or 403 => $"Key rejected ({status}).",
        SourceErrorKind.Http => $"The server answered with error {status}.",
        SourceErrorKind.Decoding => "The response couldn’t be read.",
        SourceErrorKind.MissingApiKey => "Needs an API key.",
        SourceErrorKind.NoMatchingWorks => "No unseen works match the current filters.",
        SourceErrorKind.NotPublicDomain => "The work isn’t public domain.",
        SourceErrorKind.ImageTooSmall => $"Image too small ({size.Width}×{size.Height}).",
        SourceErrorKind.UnsuitableShape => $"Too long and narrow for a wallpaper ({size.Width}×{size.Height}).",
        SourceErrorKind.UnsupportedImage => "The image couldn’t be decoded.",
        SourceErrorKind.AllSourcesFailed => $"Every enabled museum failed. Last error: {detail}",
        _ => kind.ToString(),
    };
}

/// <summary>Randomness behind a seam, so tests can make draws deterministic.</summary>
public static class SalonRandom
{
    private static readonly AsyncLocal<Random?> Override = new();

    /// <summary>The generator in use: <see cref="Random.Shared"/> unless a test installed one with <see cref="Use"/>.</summary>
    public static Random Current => Override.Value ?? Random.Shared;

    /// <summary>A uniformly random index in 0..&lt;count.</summary>
    public static int Index(int count) => Current.Next(Math.Max(count, 1));

    /// <summary>For tests: use <paramref name="random"/> in this async flow until the scope is disposed.</summary>
    public static IDisposable Use(Random random)
    {
        var previous = Override.Value;
        Override.Value = random;
        return new Restore(() => Override.Value = previous);
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
