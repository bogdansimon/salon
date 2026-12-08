using Windows.Storage;
using Windows.System;

namespace Salon.App.Views.Components;

/// <summary>Opens links, files and folders with the default apps. Failures are silent: a link that
/// doesn't open is not worth an error dialog.</summary>
public static class Launch
{
    public static async void OpenUri(Uri? uri)
    {
        if (uri is null) return;
        try { await Launcher.LaunchUriAsync(uri); }
        catch (Exception) { }
    }

    public static void OpenUri(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) OpenUri(parsed);
    }

    /// <summary>Opens an image full size in the default viewer (the Mac's Quick Look).</summary>
    public static async void OpenFile(string? path)
    {
        if (path is null || !System.IO.File.Exists(path)) return;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            await Launcher.LaunchFileAsync(file);
        }
        catch (Exception) { }
    }

    /// <summary>"metmuseum.org", without "www.".</summary>
    public static string DisplayHost(Uri url)
    {
        var host = string.IsNullOrEmpty(url.Host) ? url.ToString() : url.Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }
}
