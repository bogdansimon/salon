using System.Text;
using System.Text.Json;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Scheduling;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Salon.Core.Support;

namespace Salon.Core.Tests.Storage;

/// <summary>Files written by the macOS app (JSONEncoder.salon: sorted keys, ISO dates, upper-case UUIDs) decode here,
/// and re-encoding keeps the same field names and shapes (behaviour.md §5).</summary>
public class JsonInteropTests
{
    // As Swift's JSONEncoder writes them: " : " separators, sorted keys, no fractional seconds.
    private const string SwiftSettings = """
        {
          "avoidDock" : false,
          "avoidMenuBar" : true,
          "cacheLimitMB" : 2048,
          "changeFrequency" : "everyTwoDays",
          "changeTime" : {
            "hour" : 7,
            "minute" : 30
          },
          "highlightsOnly" : false,
          "matMargin" : "medium",
          "matStyle" : {
            "custom" : {
              "_0" : {
                "blue" : 0.6,
                "green" : 0.4,
                "red" : 0.2
              }
            }
          },
          "nextShortcut" : {
            "key" : "N",
            "keyCode" : 45,
            "modifiers" : 7
          },
          "notifyOnChange" : true,
          "objectTypes" : [
            "drawing",
            "painting"
          ],
          "resumeFrequency" : "weekly",
          "sourceEnabled" : {
            "met" : false,
            "rijks" : true
          },
          "workFit" : "whole"
        }
        """;

    private const string SwiftHistory = """
        [
          {
            "artwork" : {
              "artist" : "Johannes Vermeer",
              "artistDetails" : "Dutch, Delft 1632–1675 Delft",
              "date" : "ca. 1660–61",
              "id" : "met:437881",
              "imageRequestHeaders" : {
                "AIC-User-Agent" : "Salon/1.0"
              },
              "imageURL" : "https://images.metmuseum.org/CRDImages/ep/original/DP353257.jpg",
              "museum" : "The Metropolitan Museum of Art",
              "objectURL" : "https://www.metmuseum.org/art/collection/search/437881",
              "reportedPixelSize" : {
                "height" : 5000,
                "width" : 4000
              },
              "sourceID" : "met",
              "title" : "Young Woman with a Water Pitcher",
              "wikidataID" : "Q167873"
            },
            "id" : "5F3A9C2E-8B1D-4E6F-9A0B-1C2D3E4F5A6B",
            "keptAt" : "2026-12-08T10:15:00Z",
            "number" : 214,
            "palette" : {
              "accentDark" : {
                "blue" : 0.47058823529411764,
                "green" : 0.7137254901960784,
                "red" : 0.8313725490196079
              },
              "accentLight" : {
                "blue" : 0.13333333333333333,
                "green" : 0.3607843137254902,
                "red" : 0.47843137254901963
              },
              "edge" : {
                "blue" : 0.4196078431372549,
                "green" : 0.5176470588235295,
                "red" : 0.5607843137254902
              }
            },
            "shownAt" : "2026-12-08T09:00:00Z"
          },
          {
            "artwork" : {
              "id" : "aic:27992",
              "imageURL" : "https://www.artic.edu/iiif/2/abc/full/3000,/0/default.jpg",
              "museum" : "Art Institute of Chicago",
              "sourceID" : "aic",
              "title" : "A Sunday on La Grande Jatte — 1884"
            },
            "id" : "0A1B2C3D-4E5F-6071-8293-A4B5C6D7E8F9",
            "number" : 215,
            "shownAt" : "2026-12-09T09:00:00Z"
          }
        ]
        """;

    private const string SwiftState = """
        {
          "changeNotBefore" : "2026-12-10T08:00:00Z",
          "currentEntryIDs" : [
            "5F3A9C2E-8B1D-4E6F-9A0B-1C2D3E4F5A6B"
          ],
          "currentWallpaperFiles" : [
            "wallpaper-1-3F2A.jpg"
          ],
          "lastChange" : "2026-12-09T09:00:00Z",
          "shownCount" : 215
        }
        """;

    private const string SwiftHealth = """
        {
          "aic" : {
            "consecutiveFailures" : 2,
            "lastAttempt" : "2026-12-08T09:05:00Z",
            "lastError" : "The server answered with error 500.",
            "lastLatency" : 1.5,
            "lastSuccess" : "2026-12-07T09:00:00Z"
          },
          "met" : {
            "consecutiveFailures" : 0,
            "lastAttempt" : "2026-12-08T09:00:00Z",
            "lastLatency" : 0.42,
            "lastSuccess" : "2026-12-08T09:00:00Z"
          }
        }
        """;

    [Fact]
    public void SettingsFromTheMac()
    {
        var settings = SalonJson.Deserialize<AppSettings>(Encoding.UTF8.GetBytes(SwiftSettings))!;
        Assert.False(settings.AvoidDock);
        Assert.Equal(2048, settings.CacheLimitMB);
        Assert.Equal(ChangeFrequency.EveryTwoDays, settings.ChangeFrequency);
        Assert.Equal(new TimeOfDay(7, 30), settings.ChangeTime);
        Assert.Equal(MatMargin.Medium, settings.MatMargin);
        Assert.Equal(MatStyle.Custom(new SRGBColor(0.2, 0.4, 0.6)), settings.MatStyle);
        // A Mac key code survives as-is: the app re-records it if it means nothing on Windows.
        Assert.Equal(new GlobalShortcut(45, "N", ShortcutModifiers.Command | ShortcutModifiers.Option | ShortcutModifiers.Control), settings.NextShortcut);
        Assert.True(settings.ObjectTypes.SetEquals([ObjectType.Drawing, ObjectType.Painting]));
        Assert.Equal(ChangeFrequency.Weekly, settings.ResumeFrequency);
        Assert.False(settings.SourceEnabled["met"]);
        Assert.Equal(WorkFit.Whole, settings.WorkFit);
        AssertSameTree(SwiftSettings, SalonJson.Serialize(settings));
    }

    [Fact]
    public void HistoryFromTheMac()
    {
        var history = SalonJson.Deserialize<List<HistoryEntry>>(Encoding.UTF8.GetBytes(SwiftHistory))!;
        Assert.Equal(2, history.Count);
        var first = history[0];
        Assert.Equal(Guid.Parse("5f3a9c2e-8b1d-4e6f-9a0b-1c2d3e4f5a6b"), first.Id);
        Assert.Equal(214, first.Number);
        Assert.True(first.IsKept);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), first.ShownAt);
        Assert.Equal("#8F846B", first.Palette!.Edge.HexString);
        Assert.Equal(new PixelSize(4000, 5000), first.Artwork.ReportedPixelSize);
        Assert.False(history[1].IsKept);
        Assert.Null(history[1].Palette);

        var encoded = SalonJson.Serialize(history);
        AssertSameTree(SwiftHistory, encoded);
        var text = Encoding.UTF8.GetString(encoded);
        Assert.Contains("\"5F3A9C2E-8B1D-4E6F-9A0B-1C2D3E4F5A6B\"", text);
        Assert.Contains("\"2026-12-08T09:00:00Z\"", text);
        Assert.Contains("La Grande Jatte — 1884", text); // not \u-escaped
        Assert.DoesNotContain("\\/", text);
    }

    [Fact]
    public void HistoryEntryWithoutRequiredFieldsFails()
    {
        Assert.Throws<JsonException>(() => SalonJson.Deserialize<HistoryEntry>(
            """{"artwork":{"id":"a:1","sourceID":"a","title":"T","museum":"M","imageURL":"https://e.org/1.jpg"},"number":1,"shownAt":"2026-12-08T09:00:00Z"}"""u8));
        Assert.Throws<JsonException>(() => SalonJson.Deserialize<HistoryEntry>(
            """{"artwork":{"id":"a:1","sourceID":"a","title":"T","museum":"M","imageURL":"https://e.org/1.jpg"},"id":"5F3A9C2E-8B1D-4E6F-9A0B-1C2D3E4F5A6B","shownAt":"2026-12-08T09:00:00Z"}"""u8));
    }

    [Fact]
    public void StateFromTheMac()
    {
        var state = SalonJson.Deserialize<AppState>(Encoding.UTF8.GetBytes(SwiftState))!;
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero), state.LastChange);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero), state.ChangeNotBefore);
        Assert.Equal(215, state.ShownCount);
        Assert.Equal(["wallpaper-1-3F2A.jpg"], state.CurrentWallpaperFiles);
        Assert.Equal([Guid.Parse("5F3A9C2E-8B1D-4E6F-9A0B-1C2D3E4F5A6B")], state.CurrentEntryIds);
        AssertSameTree(SwiftState, SalonJson.Serialize(state));
    }

    [Fact]
    public void StateDefaultsAreLenientButWrongTypesFail()
    {
        var state = SalonJson.Deserialize<AppState>("""{"lastChange":null,"shownCount":null,"other":1}"""u8)!;
        Assert.Null(state.LastChange);
        Assert.Equal(0, state.ShownCount);
        Assert.Empty(state.CurrentWallpaperFiles);
        Assert.Empty(state.CurrentEntryIds);
        // Absent optionals are omitted; the rest is always written.
        using var doc = JsonDocument.Parse(SalonJson.Serialize(state));
        Assert.Equal(["currentEntryIDs", "currentWallpaperFiles", "shownCount"], doc.RootElement.EnumerateObject().Select(p => p.Name));

        Assert.Throws<JsonException>(() => SalonJson.Deserialize<AppState>("""{"shownCount":"12"}"""u8));
        Assert.Throws<JsonException>(() => SalonJson.Deserialize<AppState>("""{"lastChange":"yesterday"}"""u8));
    }

    [Fact]
    public void HealthFromTheMac()
    {
        var health = SalonJson.Deserialize<Dictionary<string, SourceHealth>>(Encoding.UTF8.GetBytes(SwiftHealth))!;
        Assert.Equal(SourceHealthStatus.Degraded, health["aic"].Status);
        Assert.Equal(TimeSpan.FromSeconds(1.5), health["aic"].LastLatency);
        Assert.Equal("The server answered with error 500.", health["aic"].LastError);
        Assert.Equal(SourceHealthStatus.Healthy, health["met"].Status);
        Assert.Null(health["met"].LastError);
        AssertSameTree(SwiftHealth, SalonJson.Serialize(health));
    }

    /// <summary>Same keys (in sorted order), same values and shapes.</summary>
    private static void AssertSameTree(string swift, byte[] csharp)
    {
        using var expected = JsonDocument.Parse(swift);
        using var actual = JsonDocument.Parse(csharp);
        var differences = new List<string>();
        JsonTree.Compare(expected.RootElement, actual.RootElement, "$", differences);
        Assert.True(differences.Count == 0, string.Join("\n", differences) + "\n" + Encoding.UTF8.GetString(csharp));
        AssertSortedKeys(actual.RootElement);
    }

    private static void AssertSortedKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = element.EnumerateObject().Select(p => p.Name).ToList();
            Assert.Equal(names.Order(StringComparer.Ordinal), names);
            foreach (var property in element.EnumerateObject()) AssertSortedKeys(property.Value);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) AssertSortedKeys(item);
        }
    }
}
