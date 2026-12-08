using System.Text;

namespace Salon.Core.Storage;

/// <summary>Full-size downloads under the data folder's <c>Images</c>, one file per artwork
/// ("aic_154235.jpg"). Evicts least-recently-used files over the size limit, never kept works.
/// Port of <c>ImageCache</c> in <c>ImageCache.swift</c>.</summary>
public sealed class ImageCache
{
    public string Directory { get; }

    public ImageCache(string directory)
    {
        Directory = directory;
        try { System.IO.Directory.CreateDirectory(directory); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        RenameLegacyFiles();
    }

    /// <summary>"aic_154235": the file name without its extension. Every code point outside
    /// <c>[A-Za-z0-9._-]</c> becomes one "_" (as the Swift regex does on Unicode scalars).</summary>
    internal string BaseName(string artworkId)
    {
        var builder = new StringBuilder(artworkId.Length);
        foreach (var rune in artworkId.EnumerateRunes())
        {
            var allowed = rune.IsAscii && (char)rune.Value is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-';
            builder.Append(allowed ? (char)rune.Value : '_');
        }
        return builder.ToString();
    }

    /// <summary>The cached file for this work, or null. A hit is touched so LRU eviction sees it as recently used.</summary>
    public string? CachedFile(string artworkId)
    {
        if (ExistingFile(BaseName(artworkId)) is not { } path) return null;
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return path;
    }

    /// <summary>Saved with the image's real extension (.jpg, .png…), so the file opens in the usual apps.</summary>
    public string Store(byte[] data, string artworkId)
    {
        var name = BaseName(artworkId);
        if (ExistingFile(name) is { } old)
        {
            try { File.Delete(old); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        var path = Path.Combine(Directory, name + "." + FileExtension(data));
        // Atomic, like Data.write(options: .atomic).
        var temp = Path.Combine(Directory, "." + name + "." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllBytes(temp, data);
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
        return path;
    }

    private string? ExistingFile(string baseName) =>
        Files().FirstOrDefault(f => Path.GetFileNameWithoutExtension(f.Path) == baseName).Path;

    /// <summary>From the file's first bytes (its "signature"); "jpg" when it can't tell.</summary>
    internal static string FileExtension(ReadOnlySpan<byte> data)
    {
        var head = data[..Math.Min(data.Length, 12)];
        if (Starts(head, [0xFF, 0xD8, 0xFF])) return "jpg";
        if (Starts(head, [0x89, 0x50, 0x4E, 0x47])) return "png";
        if (Starts(head, [0x49, 0x49, 0x2A, 0x00]) || Starts(head, [0x4D, 0x4D, 0x00, 0x2A])) return "tif";
        if (Starts(head, "RIFF"u8) && Starts(head, "WEBP"u8, 8)) return "webp";
        if (Starts(head, "GIF8"u8)) return "gif";
        return "jpg";
    }

    private static bool Starts(ReadOnlySpan<byte> head, ReadOnlySpan<byte> bytes, int offset = 0) =>
        head.Length >= offset + bytes.Length && head.Slice(offset, bytes.Length).SequenceEqual(bytes);

    /// <summary>Older builds saved every image as ".img", which Finder opens as a disk image.</summary>
    private void RenameLegacyFiles()
    {
        foreach (var path in SafeEnumerate())
        {
            if (Path.GetExtension(path) != ".img") continue;
            string extension;
            try { extension = FileExtension(ReadHead(path)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { extension = "jpg"; }
            try { File.Move(path, Path.ChangeExtension(path, extension)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static byte[] ReadHead(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[12];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return buffer[..read];
    }

    public long TotalBytes => Files().Sum(f => f.Size);

    public int FileCount => Files().Count;

    /// <summary>Deletes oldest files until under <paramref name="limitBytes"/>, skipping <paramref name="protectedIds"/>
    /// (kept works, current wallpaper).</summary>
    public void Evict(long limitBytes, IReadOnlySet<string> protectedIds)
    {
        var protectedNames = protectedIds.Select(BaseName).ToHashSet();
        var entries = new Queue<(string Path, long Size, DateTime Modified)>(Files().OrderBy(f => f.Modified));
        var total = entries.Sum(e => e.Size);
        while (total > limitBytes && entries.TryDequeue(out var oldest))
        {
            if (protectedNames.Contains(Path.GetFileNameWithoutExtension(oldest.Path))) continue;
            try { File.Delete(oldest.Path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            total -= oldest.Size;
        }
    }

    public void Clear(IReadOnlySet<string> protectedIds) => Evict(0, protectedIds);

    private List<(string Path, long Size, DateTime Modified)> Files()
    {
        var files = new List<(string, long, DateTime)>();
        foreach (var path in SafeEnumerate())
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                files.Add((path, info.Length, info.LastWriteTimeUtc));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return files;
    }

    private IEnumerable<string> SafeEnumerate()
    {
        try { return System.IO.Directory.GetFiles(Directory); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }
}
