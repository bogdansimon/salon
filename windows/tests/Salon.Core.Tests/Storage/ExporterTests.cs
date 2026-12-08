using System.Text;
using System.Text.Json;
using Salon.Core.Models;
using Salon.Core.Storage;

namespace Salon.Core.Tests.Storage;

/// <summary>Port of <c>ExporterTests</c> in <c>CoreLogicTests.swift</c>.</summary>
public class ExporterTests
{
    private static Artwork Work(string title = "T", string? artist = null, Uri? objectUrl = null, string museum = "M") => new()
    {
        Id = "met:1", SourceId = "met", Title = title, Artist = artist, Museum = museum, ObjectUrl = objectUrl,
        ImageUrl = new Uri("https://example.org/1.jpg"),
    };

    [Fact]
    public void CsvEscapingAndKeptOnly()
    {
        var artwork = Work("Cows, \"Evening\"", "A. Cuyp", new Uri("https://example.org/1"), "The Met");
        var kept = new HistoryEntry { Artwork = artwork, ShownAt = DateTimeOffset.UnixEpoch, Number = 1, KeptAt = DateTimeOffset.UnixEpoch };
        var notKept = new HistoryEntry { Artwork = artwork, ShownAt = DateTimeOffset.Now, Number = 2 };
        var csv = Encoding.UTF8.GetString(FavoritesExporter.Export([kept, notKept], FavoritesExporter.Format.Csv));
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("\"Cows, \"\"Evening\"\"\",A. Cuyp,,The Met,https://example.org/1,1970-01-01", lines[1]);
    }

    [Fact]
    public void Json()
    {
        var entry = new HistoryEntry { Artwork = Work(), ShownAt = DateTimeOffset.Now, Number = 1, KeptAt = DateTimeOffset.Now };
        using var rows = JsonDocument.Parse(FavoritesExporter.Export([entry], FavoritesExporter.Format.Json));
        Assert.Equal("T", rows.RootElement[0].GetProperty("title").GetString());
    }

    // Beyond the Swift tests: exact shapes.

    [Fact]
    public void CsvHeaderLineEndsAndUtcDates()
    {
        var entry = new HistoryEntry
        {
            Artwork = Work("Line\nbreak", objectUrl: new Uri("https://example.org/a?b=c")),
            // 23:30 in New York on the 8th is the 9th in UTC; Swift's ISO8601DateFormatter formats in UTC.
            ShownAt = new DateTimeOffset(2026, 12, 8, 23, 30, 0, TimeSpan.FromHours(-5)),
            Number = 3,
            KeptAt = new DateTimeOffset(2026, 12, 10, 0, 30, 0, TimeSpan.FromHours(2)),
        };
        var csv = Encoding.UTF8.GetString(FavoritesExporter.Export([entry], FavoritesExporter.Format.Csv));
        Assert.Equal("title,artist,date,museum,object_url,hung_on,kept_on\n\"Line\nbreak\",,,M,https://example.org/a?b=c,2026-12-09,2026-12-09\n", csv);
    }

    [Fact]
    public void EmptyCsvIsTheHeaderLine() =>
        Assert.Equal("title,artist,date,museum,object_url,hung_on,kept_on\n",
            Encoding.UTF8.GetString(FavoritesExporter.Export([], FavoritesExporter.Format.Csv)));

    [Fact]
    public void JsonRowsUseSwiftPropertyNamesAndOmitNulls()
    {
        var full = new HistoryEntry
        {
            Artwork = Work("Sunflowers", "Vincent van Gogh", new Uri("https://example.org/s")) with { Date = "1889" },
            ShownAt = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), Number = 1,
            KeptAt = new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero),
        };
        var bare = new HistoryEntry { Artwork = Work(), ShownAt = full.ShownAt, Number = 2, KeptAt = full.KeptAt };
        var bytes = FavoritesExporter.Export([full, bare], FavoritesExporter.Format.Json);
        using var rows = JsonDocument.Parse(bytes);
        Assert.Equal(["title", "artist", "date", "museum", "objectURL", "hungOn", "keptOn"],
            rows.RootElement[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["title", "museum", "hungOn", "keptOn"], rows.RootElement[1].EnumerateObject().Select(p => p.Name));
        Assert.Equal("2026-12-08", rows.RootElement[0].GetProperty("hungOn").GetString());
        Assert.Equal("https://example.org/s", rows.RootElement[0].GetProperty("objectURL").GetString());
        Assert.Contains("\n", Encoding.UTF8.GetString(bytes)); // pretty-printed
        Assert.DoesNotContain("\\/", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void FormatNames()
    {
        Assert.Equal("JSON", FavoritesExporter.Format.Json.DisplayName());
        Assert.Equal("csv", FavoritesExporter.Format.Csv.RawValue());
    }
}
