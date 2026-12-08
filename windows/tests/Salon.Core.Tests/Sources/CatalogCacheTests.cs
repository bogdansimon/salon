using Salon.Core.Sources;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Sources;

/// <summary>Port of <c>CatalogCacheTests</c> in <c>CoreLogicTests.swift</c>.</summary>
public sealed class CatalogCacheTests
{
    private static Func<Task<IReadOnlyList<string>>> Returns(params string[] entries) => () => Task.FromResult<IReadOnlyList<string>>(entries);

    [Fact]
    public async Task KeepsStaleListWhenRefreshFails()
    {
        var store = new MemoryCatalogStore();
        var cache = new CatalogCache<string>("c", store, TimeSpan.FromSeconds(60));
        var first = await cache.EntriesAsync(Returns("a", "b"), DateTimeOffset.FromUnixTimeSeconds(0));
        Assert.Equal(["a", "b"], first);
        var later = await cache.EntriesAsync(() => throw SourceException.HttpStatus(504), DateTimeOffset.FromUnixTimeSeconds(3600));
        Assert.Equal(["a", "b"], later);
    }

    [Fact]
    public async Task RefreshesWhenStale()
    {
        var cache = new CatalogCache<string>("c", new MemoryCatalogStore(), TimeSpan.FromSeconds(60));
        await cache.EntriesAsync(Returns("a"), DateTimeOffset.FromUnixTimeSeconds(0));
        var fresh = await cache.EntriesAsync(Returns("b"), DateTimeOffset.FromUnixTimeSeconds(3600));
        Assert.Equal(["b"], fresh);
    }

    // Beyond the Swift suite: the behaviour.md rules the actor gives Swift for free.

    [Fact]
    public async Task ConcurrentCallersShareOneRefresh()
    {
        var cache = new CatalogCache<string>("c", new MemoryCatalogStore(), TimeSpan.FromSeconds(60));
        var calls = 0;
        var gate = new TaskCompletionSource();
        async Task<IReadOnlyList<string>> Refresh()
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            return ["a"];
        }
        var first = cache.EntriesAsync(Refresh, DateTimeOffset.FromUnixTimeSeconds(0));
        var second = cache.EntriesAsync(Refresh, DateTimeOffset.FromUnixTimeSeconds(0));
        gate.SetResult();
        Assert.Equal(["a"], await first);
        Assert.Equal(["a"], await second);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task EmptyRefreshIsNoMatchingWorksAndPersistedListIsReused()
    {
        var store = new MemoryCatalogStore();
        var empty = new CatalogCache<string>("c", store, TimeSpan.FromSeconds(60));
        var error = await Assert.ThrowsAsync<SourceException>(() => empty.EntriesAsync(Returns(), DateTimeOffset.FromUnixTimeSeconds(0)));
        Assert.Equal(SourceErrorKind.NoMatchingWorks, error.Kind);

        await new CatalogCache<string>("c", store, TimeSpan.FromSeconds(60)).EntriesAsync(Returns("a"), DateTimeOffset.FromUnixTimeSeconds(0));
        var reloaded = new CatalogCache<string>("c", store, TimeSpan.FromSeconds(60));
        var fromDisk = await reloaded.EntriesAsync(() => throw new InvalidOperationException("must not refresh"), DateTimeOffset.FromUnixTimeSeconds(30));
        Assert.Equal(["a"], fromDisk);
        Assert.Contains("\"fetchedAt\": \"1970-01-01T00:00:00Z\"", System.Text.Encoding.UTF8.GetString(store.Files["c"]));
    }
}
