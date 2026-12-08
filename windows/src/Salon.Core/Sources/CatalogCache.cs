using System.Text.Json;
using System.Text.Json.Serialization;
using Salon.Core.Support;

namespace Salon.Core.Sources;

/// <summary>A downloaded list of candidate works for sources that can't jump to a random
/// item (Rijksmuseum pages forward only; Wikidata's query service is too slow to
/// call per pick). Refreshed when stale; on refresh failure the old list is kept.
/// Port of <c>Catalog</c> in <c>CatalogCache.swift</c>. JSON: <c>{"entries":[…],"fetchedAt":"…"}</c>.</summary>
public sealed class Catalog<TEntry>
{
    [JsonPropertyName("fetchedAt")] public required DateTimeOffset FetchedAt { get; init; }
    [JsonPropertyName("entries")] public required IReadOnlyList<TEntry> Entries { get; init; }
}

/// <summary>Where catalogs are persisted. Port of the <c>CatalogStore</c> protocol.</summary>
public interface ICatalogStore
{
    byte[]? Load(string name);
    void Save(byte[] data, string name);
}

/// <summary>Files under the data folder's <c>Catalogs</c>, one <c>&lt;name&gt;.json</c> per catalog.</summary>
public sealed class FileCatalogStore(string directory) : ICatalogStore
{
    public byte[]? Load(string name)
    {
        try { return File.ReadAllBytes(PathOf(name)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(byte[] data, string name)
    {
        try
        {
            Directory.CreateDirectory(directory);
            // Atomic, like Data.write(options: .atomic): write aside, then move over.
            var path = PathOf(name);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // try? in Swift: a catalog that can't be saved is simply fetched again next time.
        }
    }

    private string PathOf(string name) => Path.Combine(directory, name + ".json");
}

/// <summary>Loads a catalog from the store, refreshing it when older than <c>maxAge</c>.
/// Port of the <c>CatalogCache</c> actor: one refresh at a time, shared by concurrent callers.</summary>
internal sealed class CatalogCache<TEntry>(string name, ICatalogStore store, TimeSpan maxAge)
{
    private readonly Lock gate = new();
    private Catalog<TEntry>? cached;
    /// <summary>One refresh at a time: a warm-up and a pick arriving together share it.</summary>
    private Task<IReadOnlyList<TEntry>>? inFlight;

    public async Task<IReadOnlyList<TEntry>> EntriesAsync(
        Func<Task<IReadOnlyList<TEntry>>> refresh, DateTimeOffset? now = null, CancellationToken cancellationToken = default)
    {
        var time = now ?? DateTimeOffset.UtcNow;
        Task<IReadOnlyList<TEntry>> task;
        lock (gate)
        {
            if (cached is null && store.Load(name) is { } data) cached = Decode(data);
            if (cached is not null && time - cached.FetchedAt < maxAge && cached.Entries.Count > 0) return cached.Entries;
            // Like Swift's unstructured Task: the shared refresh is not cancelled with one caller.
            task = inFlight ??= Task.Run(refresh, CancellationToken.None);
        }
        try
        {
            IReadOnlyList<TEntry> entries;
            try
            {
                entries = await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate) { if (inFlight == task) inFlight = null; }
            }
            var fresh = new Catalog<TEntry> { FetchedAt = time, Entries = entries };
            if (fresh.Entries.Count == 0) throw SourceException.NoMatchingWorks();
            lock (gate) cached = fresh;
            byte[]? encoded = null;
            try { encoded = SalonJson.Serialize(fresh); }
            catch (Exception error) when (error is JsonException or NotSupportedException) { }
            if (encoded is not null) store.Save(encoded, name);
            return fresh.Entries;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Stale beats nothing: keep serving the old list when the refresh fails.
            lock (gate)
            {
                if (cached is { Entries.Count: > 0 } stale) return stale.Entries;
            }
            throw;
        }
    }

    private static Catalog<TEntry>? Decode(byte[] data)
    {
        try
        {
            var catalog = SalonJson.Deserialize<Catalog<TEntry>>(data);
            // A null list is a decoding failure in Swift (non-optional property).
            return catalog?.Entries is null ? null : catalog;
        }
        catch (JsonException) { return null; }
    }
}
