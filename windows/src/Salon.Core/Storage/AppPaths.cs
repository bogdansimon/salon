using System.Diagnostics;
using Salon.Core.Support;

namespace Salon.Core.Storage;

/// <summary>Everything Salon writes lives under one data folder. Port of <c>AppPaths</c> in
/// <c>SalonCore/Storage/AppPaths.swift</c>; the app chooses the root (the package's LocalState folder on Windows).</summary>
public sealed record AppPaths(string Root)
{
    public string Settings => Path.Combine(Root, "settings.json");
    public string History => Path.Combine(Root, "history.json");
    /// <summary>Every artwork id ever shown; survives "Clear History" so works never repeat.</summary>
    public string Shown => Path.Combine(Root, "shown.json");
    public string Health => Path.Combine(Root, "health.json");
    public string State => Path.Combine(Root, "state.json");
    public string Images => Path.Combine(Root, "Images");
    public string Wallpapers => Path.Combine(Root, "Wallpapers");
    public string Catalogs => Path.Combine(Root, "Catalogs");

    public void CreateDirectories()
    {
        foreach (var path in new[] { Root, Images, Wallpapers, Catalogs })
        {
            try { Directory.CreateDirectory(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>A JSON value stored as one file, written atomically. Port of <c>JSONFile</c> in <c>AppPaths.swift</c>.</summary>
public sealed class JsonFile<T>(string path) where T : class
{
    public string Path { get; } = path;

    /// <summary>The stored value, or null when the file is missing or unreadable.</summary>
    public T? Load()
    {
        try
        {
            return SalonJson.Deserialize<T>(File.ReadAllBytes(Path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Writes a temporary file in the same folder, then moves it over the old one.
    /// Failures are logged, not thrown, as in Swift.</summary>
    public void Save(T value)
    {
        var temp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path)) ?? ".",
            $".{System.IO.Path.GetFileName(Path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(temp)!);
            File.WriteAllBytes(temp, SalonJson.Serialize(value));
            File.Move(temp, Path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or System.Text.Json.JsonException)
        {
            Trace.TraceWarning($"Salon: couldn’t save {System.IO.Path.GetFileName(Path)}: {error.Message}");
            try { File.Delete(temp); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
