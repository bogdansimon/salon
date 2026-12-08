using System.Text.Json;
using System.Text.RegularExpressions;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Scheduling;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Salon.Core.Support;

namespace Salon.Core.Tests.Storage;

/// <summary>Port of <c>SettingsTests</c> in <c>CoreLogicTests.swift</c>, plus the Windows shortcut defaults.</summary>
public class SettingsTests
{
    private static AppSettings Decode(string json) => JsonSerializer.Deserialize<AppSettings>(json, SalonJson.Options)!;

    [Fact]
    public void EmptyFileGivesDefaults()
    {
        var settings = Decode("{}");
        Assert.Equal(new AppSettings(), settings);
        Assert.True(settings.ObjectTypes.SetEquals([ObjectType.Painting]));
        Assert.True(settings.HighlightsOnly);
        Assert.Equal(ChangeFrequency.Daily, settings.ChangeFrequency);
        Assert.False(settings.NotifyOnChange);
        Assert.Equal(WorkFit.Auto, settings.WorkFit);
    }

    [Fact]
    public void FillScreenRendersWithTheDefaultMat()
    {
        var settings = new AppSettings { MatMargin = MatMargin.Large, AvoidDock = false, MatStyle = MatStyle.Neutral };
        Assert.Equal(settings, settings.ForRendering); // Auto keeps the user's mat
        settings = settings with { WorkFit = WorkFit.Fill };
        var rendered = settings.ForRendering;
        var defaults = new AppSettings();
        Assert.Equal(defaults.MatMargin, rendered.MatMargin);
        Assert.Equal(defaults.AvoidDock, rendered.AvoidDock);
        Assert.Equal(defaults.MatStyle, rendered.MatStyle);
        Assert.Equal(WorkFit.Fill, rendered.WorkFit);
    }

    [Fact]
    public void OldAlwaysUseMatBecomesWholeWork()
    {
        var settings = Decode("""{"alwaysUseMat": true}""");
        Assert.Equal(WorkFit.Whole, settings.WorkFit);
        Assert.Equal(MatStyle.Auto, settings.MatStyle);
        Assert.Equal(MatMargin.Flush, settings.MatMargin);
        Assert.True(settings.AvoidDock);
        Assert.True(settings.AvoidMenuBar);
        Assert.Equal("Ctrl+Alt+Win+N", settings.NextShortcut?.DisplayString);
    }

    [Fact]
    public void RoundTrip()
    {
        var settings = new AppSettings
        {
            MatStyle = MatStyle.Custom(SRGBColor.Hex("#336699")),
            ObjectTypes = new HashSet<ObjectType> { ObjectType.Painting, ObjectType.Drawing },
            SourceEnabled = new Dictionary<SourceId, bool> { ["rijks"] = false },
            NextShortcut = null,
        };
        var decoded = SalonJson.Deserialize<AppSettings>(SalonJson.Serialize(settings));
        Assert.Equal(settings, decoded);
    }

    [Fact]
    public void SettingsNeverContainApiKeys()
    {
        var json = System.Text.Encoding.UTF8.GetString(SalonJson.Serialize(new AppSettings())).ToLowerInvariant();
        Assert.DoesNotMatch(new Regex("api_?key|token|secret"), json);
    }

    // Windows specifics and C# value semantics.

    [Fact]
    public void WindowsDefaultShortcutIsCtrlAltWinN()
    {
        var shortcut = GlobalShortcut.DefaultNext;
        Assert.Equal(0x4E, shortcut.KeyCode);
        Assert.Equal("N", shortcut.Key);
        Assert.Equal((ShortcutModifiers)7, shortcut.Modifiers);
        Assert.Equal("Ctrl+Alt+Win+N", shortcut.DisplayString);
        Assert.Equal(shortcut, new AppSettings().NextShortcut);
        Assert.Equal("""{"key":"N","keyCode":78,"modifiers":7}""",
            JsonSerializer.Serialize(shortcut, new JsonSerializerOptions(SalonJson.Options) { WriteIndented = false }));
    }

    [Theory]
    [InlineData(ShortcutModifiers.Control | ShortcutModifiers.Option | ShortcutModifiers.Shift | ShortcutModifiers.Command, "Ctrl+Alt+Shift+Win+K")]
    [InlineData(ShortcutModifiers.Shift | ShortcutModifiers.Command, "Shift+Win+K")]
    [InlineData(ShortcutModifiers.Option, "Alt+K")]
    [InlineData(ShortcutModifiers.None, "K")]
    public void DisplayStringOrder(ShortcutModifiers modifiers, string expected) =>
        Assert.Equal(expected, new GlobalShortcut(0x4B, "k", modifiers).DisplayString);

    [Fact]
    public void EqualityComparesSetsAndDictionariesByContent()
    {
        var a = new AppSettings
        {
            ObjectTypes = new HashSet<ObjectType> { ObjectType.Print, ObjectType.Painting },
            SourceEnabled = new Dictionary<SourceId, bool> { ["met"] = true, ["aic"] = false },
        };
        var b = new AppSettings
        {
            ObjectTypes = new HashSet<ObjectType> { ObjectType.Painting, ObjectType.Print },
            SourceEnabled = new Dictionary<SourceId, bool> { ["aic"] = false, ["met"] = true },
        };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, b with { SourceEnabled = new Dictionary<SourceId, bool> { ["aic"] = true, ["met"] = true } });
        Assert.NotEqual(a, b with { NextShortcut = null });
    }

    [Fact]
    public void EncodesEveryKeySortedWithSortedObjectTypes()
    {
        var settings = new AppSettings
        {
            ObjectTypes = new HashSet<ObjectType> { ObjectType.Print, ObjectType.Drawing, ObjectType.Painting },
            SourceEnabled = new Dictionary<SourceId, bool> { ["smk"] = true, ["met"] = false },
            NextShortcut = null,
        };
        using var doc = JsonDocument.Parse(SalonJson.Serialize(settings));
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(["avoidDock", "avoidMenuBar", "cacheLimitMB", "changeFrequency", "changeTime", "highlightsOnly", "matMargin",
            "matStyle", "nextShortcut", "notifyOnChange", "objectTypes", "resumeFrequency", "sourceEnabled", "workFit"], keys);
        Assert.Equal(["drawing", "painting", "print"], doc.RootElement.GetProperty("objectTypes").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("nextShortcut").ValueKind);
        Assert.Equal(["met", "smk"], doc.RootElement.GetProperty("sourceEnabled").EnumerateObject().Select(p => p.Name));
        Assert.Equal("none", doc.RootElement.GetProperty("matMargin").GetString());
        Assert.True(doc.RootElement.GetProperty("matStyle").GetProperty("auto").ValueKind == JsonValueKind.Object);
    }

    [Fact]
    public void NonObjectDocumentFailsAndLoadsAsNothing()
    {
        Assert.Throws<JsonException>(() => Decode("[]"));
        Assert.Throws<JsonException>(() => Decode("\"settings\""));
    }

    [Fact]
    public void IsEnabledFallsBackToTheSourceDefault()
    {
        var on = new StubSource("met", enabledByDefault: true);
        var off = new StubSource("wikidata", enabledByDefault: false);
        var settings = new AppSettings();
        Assert.True(settings.IsEnabled(on));
        Assert.False(settings.IsEnabled(off));
        settings = settings with { SourceEnabled = new Dictionary<SourceId, bool> { ["met"] = false, ["wikidata"] = true } };
        Assert.False(settings.IsEnabled(on));
        Assert.True(settings.IsEnabled(off));
    }

    [Fact]
    public void ChangeScheduleUsesTheFrequencyAndTime()
    {
        var schedule = new AppSettings { ChangeFrequency = ChangeFrequency.Weekly, ChangeTime = new TimeOfDay(7, 15) }.ChangeSchedule;
        Assert.Equal(ChangeFrequency.Weekly, schedule.Frequency);
        Assert.Equal(new TimeOfDay(7, 15), schedule.Time);
        Assert.Same(TimeZoneInfo.Local, schedule.TimeZone);
    }

    private sealed class StubSource(string id, bool enabledByDefault) : IArtSource
    {
        public SourceId Id { get; } = id;
        public SourceInfo Info { get; } = new()
        {
            Name = id, ShortName = id, SupportedTypes = new HashSet<ObjectType> { ObjectType.Painting }, HasQualityFlag = false,
            Credit = id, Homepage = new Uri("https://example.org"), Website = new Uri("https://example.org"), EnabledByDefault = enabledByDefault,
        };
        public Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
