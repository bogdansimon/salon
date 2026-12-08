using System.Diagnostics;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Windows.Security.Credentials;

namespace Salon.App.Services;

/// <summary>API keys in the Windows Credential Locker (<see cref="PasswordVault"/>): resource
/// <c>xyz.bogdansimon.salon.api-keys</c>, user name = source id. Port of <c>KeychainStore</c>.</summary>
public sealed class SecretStore : ISecretStore
{
    private readonly PasswordVault vault = new();

    public string? Key(SourceId source)
    {
        try
        {
            var credential = vault.Retrieve(ISecretStore.Service, source.RawValue);
            credential.RetrievePassword();
            return string.IsNullOrEmpty(credential.Password) ? null : credential.Password;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Retrieve throws ("Element not found") when there is no key.
            return null;
        }
    }

    public bool SetKey(string? key, SourceId source)
    {
        Remove(source);
        if (string.IsNullOrEmpty(key)) return true;
        try
        {
            vault.Add(new PasswordCredential(ISecretStore.Service, source.RawValue, key));
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: couldn’t store the key for {source}: {error.Message}");
            return false;
        }
    }

    private void Remove(SourceId source)
    {
        try
        {
            foreach (var credential in vault.FindAllByResource(ISecretStore.Service))
                if (credential.UserName == source.RawValue) vault.Remove(credential);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // FindAllByResource throws when the resource has no credentials at all.
        }
    }
}
