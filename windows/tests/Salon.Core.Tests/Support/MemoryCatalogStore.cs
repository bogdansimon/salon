using System.Collections.Concurrent;
using Salon.Core.Sources;

namespace Salon.Core.Tests.Support;

/// <summary>In-memory catalog store for sources that cache lists. Port of <c>MemoryCatalogStore</c> in <c>FixtureHTTPClient.swift</c>.</summary>
public sealed class MemoryCatalogStore : ICatalogStore
{
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    public byte[]? Load(string name) => Files.TryGetValue(name, out var data) ? data : null;

    public void Save(byte[] data, string name) => Files[name] = data;
}
