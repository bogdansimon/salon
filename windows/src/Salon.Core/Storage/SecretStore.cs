using Salon.Core.Sources;

namespace Salon.Core.Storage;

/// <summary>API keys, one per source, kept only in the OS secret store (Credential Locker on Windows,
/// the login Keychain on macOS). Port of <c>KeychainStore</c>; the app supplies the platform implementation.</summary>
public interface ISecretStore
{
    /// <summary>The service (Keychain) / resource (Credential Locker) name every key is stored under.</summary>
    public const string Service = "xyz.bogdansimon.salon.api-keys";

    string? Key(SourceId source);

    /// <summary>Replaces the stored key; null or empty removes it (and counts as success).</summary>
    bool SetKey(string? key, SourceId source);
}

/// <summary>An in-memory <see cref="ISecretStore"/>, for tests.</summary>
public sealed class MemorySecretStore : ISecretStore
{
    private readonly Dictionary<SourceId, string> keys = new();
    private readonly Lock gate = new();

    public string? Key(SourceId source)
    {
        lock (gate) return keys.TryGetValue(source, out var key) ? key : null;
    }

    public bool SetKey(string? key, SourceId source)
    {
        lock (gate)
        {
            keys.Remove(source);
            if (!string.IsNullOrEmpty(key)) keys[source] = key;
            return true;
        }
    }
}
