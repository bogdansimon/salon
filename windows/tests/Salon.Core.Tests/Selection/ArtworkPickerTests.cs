using Salon.Core.Models;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Selection;

/// <summary>Port of <c>ArtworkPickerTests.swift</c>.</summary>
public sealed class ArtworkPickerTests : IDisposable
{
    private readonly string cacheDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("D").ToUpperInvariant());

    public void Dispose()
    {
        if (Directory.Exists(cacheDirectory)) Directory.Delete(cacheDirectory, recursive: true);
    }

    private static ArtworkPicker.Request Request(IEnumerable<SourceId> enabled, IEnumerable<string>? excluded = null) => new()
    {
        ObjectTypes = new HashSet<ObjectType> { ObjectType.Painting },
        HighlightsOnly = true,
        EnabledSources = enabled.ToHashSet(),
        ExcludedIds = (excluded ?? []).ToHashSet(),
    };

    [Fact]
    public void CacheUsesTheRealExtensionAndRenamesOldImgFiles()
    {
        Directory.CreateDirectory(cacheDirectory);
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0]; // JPEG header
        File.WriteAllBytes(Path.Combine(cacheDirectory, "met_1.img"), jpeg);
        var cache = new ImageCache(cacheDirectory);
        Assert.Equal("met_1.jpg", Path.GetFileName(cache.CachedFile("met:1")));
        Assert.Equal("aic_2.jpg", Path.GetFileName(cache.Store(jpeg, "aic:2")));
        Assert.Equal(2, cache.FileCount);
    }

    [Fact]
    public async Task FallsBackWhenASourceFails()
    {
        var http = new FixtureHttpClient().OnData("good.example/", TestImages.JpegData(3200, 2000));
        var broken = new StubSource("broken", error: SourceException.HttpStatus(503));
        var good = new StubSource("good", sizes: [new PixelSize(3200, 2000)]);
        var picker = new ArtworkPicker([broken, good], http, new ImageCache(cacheDirectory));
        var events = new EventLog();

        var picked = await picker.PickAsync(Request([broken.Id, good.Id]), report: events.Add);

        Assert.Equal(good.Id, picked.Artwork.SourceId);
        Assert.Equal(new PixelSize(3200, 2000), picked.PixelSize);
        Assert.Contains(events.Entries, e => e.Id == good.Id && e.Kind == "success");
    }

    [Fact]
    public async Task RejectsImagesBelowThreshold()
    {
        var http = new FixtureHttpClient().OnData("good.example/", TestImages.JpegData(2400, 1600));
        // The source doesn't report a size, so the picker must check the download.
        var source = new StubSource("good", sizes: [null, null, null]);
        var picker = new ArtworkPicker([source], http, new ImageCache(cacheDirectory));

        var error = await Assert.ThrowsAsync<SourceException>(() => picker.PickAsync(Request([source.Id])));
        Assert.Equal(SourceErrorKind.AllSourcesFailed, error.Kind);
        Assert.Contains("too small", error.Detail);
        Assert.Equal(0, new ImageCache(cacheDirectory).FileCount); // rejected downloads are deleted
    }

    [Fact]
    public async Task ReportedSmallSizeSkipsDownload()
    {
        var http = new FixtureHttpClient();
        var small = new PixelSize(795, 1024);
        var source = new StubSource("good", sizes: Enumerable.Repeat<PixelSize?>(small, ArtworkPicker.AttemptsPerSource).ToArray());
        var picker = new ArtworkPicker([source], http, new ImageCache(cacheDirectory));
        try { await picker.PickAsync(Request([source.Id])); }
        catch (SourceException) { }
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task HandscrollShapesAreSkippedForTheNextWork()
    {
        var http = new FixtureHttpClient().OnData("good.example/", TestImages.JpegData(3200, 2400));
        // A 3400×79 handscroll (seen live from Cleveland), then a normal work.
        var source = new StubSource("good", sizes: [new PixelSize(3400, 79), new PixelSize(3200, 2400)]);
        var picker = new ArtworkPicker([source], http, new ImageCache(cacheDirectory));
        var picked = await picker.PickAsync(Request([source.Id]));
        Assert.Equal("good:2", picked.Artwork.Id);
    }

    [Fact]
    public async Task ThreeThousandPixelsIsAccepted()
    {
        var http = new FixtureHttpClient().OnData("good.example/", TestImages.JpegData(3000, 2348));
        var source = new StubSource("good", sizes: [new PixelSize(3000, 2348)]);
        var picker = new ArtworkPicker([source], http, new ImageCache(cacheDirectory));
        var picked = await picker.PickAsync(Request([source.Id]));
        Assert.Equal(3000, picked.PixelSize.LongSide);
    }

    [Fact]
    public async Task PassesShownWorksToSources()
    {
        var http = new FixtureHttpClient().OnData("good.example/", TestImages.JpegData(3200, 2000));
        var source = new StubSource("good", sizes: [new PixelSize(3200, 2000)]);
        var picker = new ArtworkPicker([source], http, new ImageCache(cacheDirectory));
        await picker.PickAsync(Request([source.Id], excluded: ["good:old"]));
        Assert.Equal(new HashSet<string> { "good:old" }, source.LastExcluded);
    }

    [Fact]
    public void DisabledAndUnsupportedSourcesAreSkipped()
    {
        var paintings = new StubSource("a");
        var printsOnly = new StubSource("b", types: [ObjectType.Print]);
        var disabled = new StubSource("c");
        var picker = new ArtworkPicker([paintings, printsOnly, disabled], new FixtureHttpClient(), new ImageCache(cacheDirectory));
        var order = picker.CandidateOrder(Request([paintings.Id, printsOnly.Id]));
        Assert.Equal([paintings.Id], order.Select(s => s.Id));
    }

    [Fact]
    public void FailingSourcesAreSkippedUnlessNothingElseIsLeft()
    {
        StubSource a = new("a"), b = new("b");
        var picker = new ArtworkPicker([a, b], new FixtureHttpClient(), new ImageCache(cacheDirectory));
        var request = Request([a.Id, b.Id]) with { FailingSources = new HashSet<SourceId> { a.Id } };
        Assert.Equal([b.Id], picker.CandidateOrder(request).Select(s => s.Id));
        request = request with { FailingSources = new HashSet<SourceId> { a.Id, b.Id } };
        Assert.Equal(new HashSet<SourceId> { a.Id, b.Id }, picker.CandidateOrder(request).Select(s => s.Id).ToHashSet());
    }

    [Fact]
    public void KeyedSourceWithoutKeyIsSkipped()
    {
        var keyed = new StubSource("k", needsKey: true);
        var picker = new ArtworkPicker([keyed], new FixtureHttpClient(), new ImageCache(cacheDirectory));
        Assert.Empty(picker.CandidateOrder(Request([keyed.Id])));
    }
}

/// <summary>A source that hands out numbered works with the given reported sizes, or fails.</summary>
internal sealed class StubSource : IArtSource
{
    private readonly Lock gate = new();
    private readonly Queue<PixelSize?> sizes;
    private readonly SourceException? error;
    private int counter;
    private IReadOnlySet<string> lastExcluded = new HashSet<string>();

    public StubSource(string id, PixelSize?[]? sizes = null, SourceException? error = null, ObjectType[]? types = null, bool needsKey = false)
    {
        Id = new SourceId(id);
        this.sizes = new Queue<PixelSize?>(sizes ?? []);
        this.error = error;
        Info = new SourceInfo
        {
            Name = id, ShortName = id, SupportedTypes = (types ?? [ObjectType.Painting]).ToHashSet(), HasQualityFlag = true,
            RequiresApiKey = needsKey, Credit = "", Homepage = new Uri("https://example.org"), Website = new Uri("https://example.org"),
        };
    }

    public SourceId Id { get; }
    public SourceInfo Info { get; }

    public IReadOnlySet<string> LastExcluded { get { lock (gate) return lastExcluded; } }

    public Task<Artwork> RandomArtworkAsync(ArtworkQuery query, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            lastExcluded = query.ExcludedIds;
            if (error is not null) return Task.FromException<Artwork>(error);
            counter++;
            var size = sizes.Count == 0 ? null : sizes.Dequeue();
            return Task.FromResult(new Artwork
            {
                Id = $"{Id.RawValue}:{counter}", SourceId = Id, Title = $"Work {counter}", Museum = "Stub",
                ImageUrl = new Uri($"https://{Id.RawValue}.example/{counter}.jpg"), ReportedPixelSize = size,
            });
        }
    }

    public Task HealthCheckAsync(string? apiKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class EventLog
{
    private readonly Lock gate = new();
    private readonly List<(SourceId Id, string Kind)> entries = [];

    public IReadOnlyList<(SourceId Id, string Kind)> Entries { get { lock (gate) return [.. entries]; } }

    public Task Add(SourceId id, HealthEvent healthEvent)
    {
        lock (gate)
        {
            entries.Add((id, healthEvent switch
            {
                HealthEvent.Success => "success",
                HealthEvent.Failure => "failure",
                _ => "other",
            }));
        }
        return Task.CompletedTask;
    }
}
