using System.Text.Json;
using Salon.Core.Models;
using Salon.Core.Storage;
using Salon.Core.Support;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Models;

/// <summary><c>text.json</c>: Text.plain, splitArtist, years, ArtistDetails and the exporter's csvField.</summary>
public class TextVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("text");

    [Theory, MemberData(nameof(Cases))]
    public void Vector(string name)
    {
        var c = Vectors.Case("text", name);
        var value = c.Input.GetProperty("value");
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var expected = c.Expected;
        switch (c.Input.GetProperty("fn").GetString())
        {
            case "plain":
                Assert.Equal(StringOrNull(expected), Text.Plain(text));
                break;
            case "splitArtist":
                var (artist, details) = Text.SplitArtist(text);
                Assert.Equal(StringOrNull(expected.GetProperty("name")), artist);
                Assert.Equal(StringOrNull(expected.GetProperty("details")), details);
                break;
            case "years":
                Assert.Equal(expected.EnumerateArray().Select(e => e.GetInt32()).ToList(), Text.Years(text));
                break;
            case "artistDetails":
                var split = new ArtistDetails(text);
                Assert.Equal(StringOrNull(expected.GetProperty("lifespan")), split.Lifespan);
                Assert.Equal(StringOrNull(expected.GetProperty("nationality")), split.Nationality);
                break;
            case "csvField":
                Assert.Equal(expected.GetString(), FavoritesExporter.CsvField(text));
                break;
            default:
                throw new InvalidOperationException($"unknown fn in {name}");
        }
    }

    private static string? StringOrNull(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetString();
}
