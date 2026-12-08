using System.Globalization;

namespace Salon.App.Views.Components;

/// <summary>Byte counts as the Mac's ByteCountFormatter shows them.</summary>
public static class ByteText
{
    /// <summary>File sizes, decimal units: "412 MB", "1.2 GB".</summary>
    public static string File(long bytes)
    {
        var culture = CultureInfo.CurrentCulture;
        if (bytes < 1_000) return bytes == 0 ? "Zero KB" : bytes.ToString(culture) + " bytes";
        if (bytes < 1_000_000) return Math.Round(bytes / 1_000.0).ToString("0", culture) + " KB";
        if (bytes < 1_000_000_000) return (bytes / 1_000_000.0).ToString("0", culture) + " MB";
        return (bytes / 1_000_000_000.0).ToString("0.##", culture) + " GB";
    }

    /// <summary>Memory sizes from megabytes, binary units: 512 → "512 MB", 1024 → "1 GB", 5120 → "5 GB".</summary>
    public static string Megabytes(int megabytes)
    {
        var culture = CultureInfo.CurrentCulture;
        return megabytes >= 1024 && megabytes % 1024 == 0
            ? (megabytes / 1024).ToString(culture) + " GB"
            : megabytes >= 1024 ? (megabytes / 1024.0).ToString("0.#", culture) + " GB" : megabytes.ToString(culture) + " MB";
    }
}
