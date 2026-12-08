using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Support;

namespace Salon.Core.Storage;

/// <summary>One hung work. The history file is an array of these, oldest first.
/// Port of <c>HistoryEntry</c> in <c>SalonCore/Storage/History.swift</c>.</summary>
public sealed record HistoryEntry
{
    [JsonPropertyName("id"), JsonRequired] public Guid Id { get; init; } = Guid.NewGuid();
    [JsonPropertyName("artwork")] public required Artwork Artwork { get; init; }
    [JsonPropertyName("shownAt")] public required DateTimeOffset ShownAt { get; init; }
    /// <summary>"No. 214": the running count of works shown.</summary>
    [JsonPropertyName("number")] public required int Number { get; init; }
    [JsonPropertyName("keptAt")] public DateTimeOffset? KeptAt { get; init; }
    [JsonPropertyName("palette")] public ArtworkPalette? Palette { get; init; }

    [JsonIgnore] public bool IsKept => KeptAt is not null;
}

/// <summary>Persistent bits that aren't settings or history (state.json). Port of <c>AppState</c>:
/// every key is optional (absent or null gives the default), but a present value of the wrong type fails the file.</summary>
[JsonConverter(typeof(AppStateJsonConverter))]
public sealed class AppState
{
    /// <summary>When the wallpaper last changed (for the schedule).</summary>
    public DateTimeOffset? LastChange { get; set; }
    /// <summary>After a schedule edit that would be overdue, the next automatic change waits
    /// until this time instead of happening at once. Cleared by the next change.</summary>
    public DateTimeOffset? ChangeNotBefore { get; set; }
    /// <summary>Running count for "No. 214"; never reset, so numbers stay unique.</summary>
    public int ShownCount { get; set; }
    /// <summary>Rendered wallpaper files currently on screen (kept during cleanup).</summary>
    public List<string> CurrentWallpaperFiles { get; set; } = [];
    /// <summary>History entries on screen right now; the first is the main display's (shown on the card).</summary>
    public List<Guid> CurrentEntryIds { get; set; } = [];
}

public sealed class AppStateJsonConverter : JsonConverter<AppState>
{
    public override AppState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("state.json must be an object.");
        var o = SalonJson.Options;
        return new AppState
        {
            LastChange = Present(root, "lastChange") is { } last ? last.Deserialize<DateTimeOffset>(o) : null,
            ChangeNotBefore = Present(root, "changeNotBefore") is { } notBefore ? notBefore.Deserialize<DateTimeOffset>(o) : null,
            ShownCount = Present(root, "shownCount") is { } count ? count.Deserialize<int>(o) : 0,
            CurrentWallpaperFiles = Present(root, "currentWallpaperFiles") is { } files ? files.Deserialize<List<string>>(o) ?? [] : [],
            CurrentEntryIds = Present(root, "currentEntryIDs") is { } ids ? ids.Deserialize<List<Guid>>(o) ?? [] : [],
        };
    }

    public override void Write(Utf8JsonWriter writer, AppState value, JsonSerializerOptions options)
    {
        var o = SalonJson.Options;
        writer.WriteStartObject();
        if (value.ChangeNotBefore is { } notBefore) writer.WriteString("changeNotBefore", SalonJson.FormatDate(notBefore));
        writer.WritePropertyName("currentEntryIDs");
        JsonSerializer.Serialize(writer, value.CurrentEntryIds, o);
        writer.WritePropertyName("currentWallpaperFiles");
        JsonSerializer.Serialize(writer, value.CurrentWallpaperFiles, o);
        if (value.LastChange is { } last) writer.WriteString("lastChange", SalonJson.FormatDate(last));
        writer.WriteNumber("shownCount", value.ShownCount);
        writer.WriteEndObject();
    }

    /// <summary>Swift's <c>decodeIfPresent</c>: an absent key or a null value is "not present".</summary>
    private static JsonElement? Present(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;
}

/// <summary>Saved works out as JSON or CSV (Settings › Storage › Export). Port of <c>FavoritesExporter</c>.</summary>
public static class FavoritesExporter
{
    public enum Format { Json, Csv }

    private static readonly JsonWriterOptions JsonWriting = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>"json" / "csv", also the file extension.</summary>
    public static string RawValue(this Format format) => format == Format.Json ? "json" : "csv";

    /// <summary>"JSON" / "CSV".</summary>
    public static string DisplayName(this Format format) => format.RawValue().ToUpperInvariant();

    /// <summary>The Saved entries (in the given order) as UTF-8. JSON rows use the keys title, artist, date, museum,
    /// objectURL, hungOn and keptOn (absent values omitted); CSV uses the header
    /// <c>title,artist,date,museum,object_url,hung_on,kept_on</c> with <c>\n</c> line ends, including a trailing one.
    /// Dates are <c>YYYY-MM-DD</c> in UTC, as Swift's <c>ISO8601DateFormatter</c> with <c>.withFullDate</c>.</summary>
    public static byte[] Export(IEnumerable<HistoryEntry> entries, Format format)
    {
        var rows = entries.Where(e => e.IsKept).Select(e => new Row(
            e.Artwork.Title, e.Artwork.Artist, e.Artwork.Date, e.Artwork.Museum, e.Artwork.ObjectUrl?.OriginalString,
            Day(e.ShownAt), e.KeptAt is { } kept ? Day(kept) : null)).ToList();

        if (format == Format.Json)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, JsonWriting))
            {
                writer.WriteStartArray();
                foreach (var row in rows)
                {
                    writer.WriteStartObject();
                    writer.WriteString("title", row.Title);
                    if (row.Artist is not null) writer.WriteString("artist", row.Artist);
                    if (row.Date is not null) writer.WriteString("date", row.Date);
                    writer.WriteString("museum", row.Museum);
                    if (row.ObjectUrl is not null) writer.WriteString("objectURL", row.ObjectUrl);
                    writer.WriteString("hungOn", row.HungOn);
                    if (row.KeptOn is not null) writer.WriteString("keptOn", row.KeptOn);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            return buffer.ToArray();
        }

        var text = new StringBuilder("title,artist,date,museum,object_url,hung_on,kept_on\n");
        foreach (var row in rows)
        {
            string?[] fields = [row.Title, row.Artist, row.Date, row.Museum, row.ObjectUrl, row.HungOn, row.KeptOn];
            text.Append(string.Join(",", fields.Select(CsvField))).Append('\n');
        }
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ToString());
    }

    /// <summary>RFC 4180: quote fields containing commas, quotes or newlines; double inner quotes.</summary>
    internal static string CsvField(string? value)
    {
        if (value is null) return "";
        if (value.IndexOfAny([',', '"', '\n', '\r']) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static string Day(DateTimeOffset date) =>
        date.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Row(string Title, string? Artist, string? Date, string Museum, string? ObjectUrl, string HungOn, string? KeptOn);
}
