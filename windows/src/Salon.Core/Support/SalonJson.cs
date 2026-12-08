using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Salon.Core.Support;

/// <summary>The JSON conventions shared with the macOS app (behaviour.md §5, <c>Coding.swift</c>):
/// pretty-printed UTF-8, sorted camelCase keys, absent optionals omitted, ISO 8601 UTC dates without
/// fractional seconds, upper-case UUIDs, URLs as absolute strings.</summary>
public static class SalonJson
{
    /// <summary>For everything Salon writes to (and reads from) its data folder.</summary>
    public static readonly JsonSerializerOptions Options = Create(indented: true);

    /// <summary>For API responses: case-insensitive, tolerant of numbers in strings.</summary>
    public static readonly JsonSerializerOptions Lenient = new(Create(indented: false))
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = indented,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // Keep "–", "’" and "/" readable, as Swift's .withoutEscapingSlashes does.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SortProperties } },
        };
        options.Converters.Add(new IsoDateTimeOffsetConverter());
        options.Converters.Add(new UpperGuidConverter());
        options.Converters.Add(new AbsoluteUriConverter());
        options.MakeReadOnly();
        return options;
    }

    /// <summary>Swift's encoder uses .sortedKeys; sort properties by JSON name (ordinal).</summary>
    private static void SortProperties(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object) return;
        var ordered = info.Properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        for (var i = 0; i < ordered.Count; i++) ordered[i].Order = i;
    }

    /// <summary>"2026-12-08T09:00:00Z". Reading also accepts offsets and fractional seconds.</summary>
    public static string FormatDate(DateTimeOffset date) =>
        date.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseDate(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    public static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static T? Deserialize<T>(ReadOnlySpan<byte> json) => JsonSerializer.Deserialize<T>(json, Options);
}

public sealed class IsoDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? throw new JsonException("Expected a date string.");
        try { return SalonJson.ParseDate(text); }
        catch (FormatException error) { throw new JsonException($"Bad date '{text}'.", error); }
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(SalonJson.FormatDate(value));
}

public sealed class UpperGuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Guid.TryParse(reader.GetString(), out var guid) ? guid : throw new JsonException("Expected a UUID string.");

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
}

public sealed class AbsoluteUriConverter : JsonConverter<Uri>
{
    public override Uri? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Uri.TryCreate(reader.GetString(), UriKind.Absolute, out var uri) ? uri : throw new JsonException("Expected an absolute URL.");

    public override void Write(Utf8JsonWriter writer, Uri value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.OriginalString);
}
