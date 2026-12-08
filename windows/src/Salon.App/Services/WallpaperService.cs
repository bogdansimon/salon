using System.Diagnostics;
using System.Runtime.InteropServices;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Sources;
using Salon.Core.Storage;
using SkiaSharp;

namespace Salon.App.Services;

/// <summary>Renders artworks at each monitor's native resolution and sets them as the desktop
/// picture, per monitor, through <c>IDesktopWallpaper</c>. Port of <c>WallpaperService.swift</c>.</summary>
/// <remarks>Windows 11 keeps a wallpaper per virtual desktop, but <c>IDesktopWallpaper</c> sets it on all of them,
/// so there is no Space-switch hook like the Mac's. <see cref="ReapplyAsync"/> is the equivalent of
/// <c>hangOnActiveSpace</c>: it puts the rendered files back where a monitor shows something else.</remarks>
public sealed partial class WallpaperService(string directory, bool dryRun = false)
{
    /// <summary>One monitor as IDesktopWallpaper knows it, with what the renderer needs.</summary>
    private sealed record Monitor(string Id, WallpaperRenderer.Display Display);

    /// <summary>Applies never overlap: a later one's clean-up must not delete an earlier one's files mid-flight.</summary>
    private readonly SemaphoreSlim gate = new(1, 1);

    public string Directory { get; } = directory;

    /// <summary>Renders <paramref name="imageFile"/> for every monitor and sets it. Returns the written file names,
    /// in monitor order. Rendering runs on a background thread.</summary>
    /// <exception cref="SourceException">When the image can't be decoded or rendered.</exception>
    public async Task<List<string>> ApplyAsync(string imageFile, ArtworkPalette palette, AppSettings settings, bool darkAppearance)
    {
        settings = settings.ForRendering;
        await gate.WaitAsync();
        try
        {
            return await Task.Run(() => Apply(imageFile, palette, settings, darkAppearance));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Puts the already-rendered files back on any monitor that shows something else
    /// (<c>hangOnActiveSpace</c>). <paramref name="fileNames"/> are in monitor order, as <see cref="ApplyAsync"/> returns them.</summary>
    public async Task ReapplyAsync(IReadOnlyList<string> fileNames)
    {
        if (dryRun || fileNames.Count == 0) return;
        var names = fileNames.ToList();
        await gate.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                WithDesktopWallpaper(wallpaper =>
                {
                    var monitors = Monitors(wallpaper, avoidDock: false);
                    for (var index = 0; index < monitors.Count; index++)
                    {
                        var file = Path.Combine(Directory, names[index % names.Count]);
                        if (!File.Exists(file)) continue;
                        string? shown = null;
                        try { shown = wallpaper.GetWallpaper(monitors[index].Id); }
                        catch (COMException) { }
                        if (string.Equals(shown, file, StringComparison.OrdinalIgnoreCase)) continue;
                        wallpaper.SetWallpaper(monitors[index].Id, file);
                    }
                });
            });
        }
        catch (Exception error) when (error is COMException or InvalidCastException or IOException)
        {
            Trace.TraceWarning($"Salon: couldn’t re-apply the wallpaper: {error.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    private List<string> Apply(string imageFile, ArtworkPalette palette, AppSettings settings, bool dark)
    {
        var options = new WallpaperRenderer.Options(
            settings.WorkFit,
            settings.MatMargin,
            PaletteRules.MatColor(settings.MatStyle, palette.Edge, dark));
        var written = new List<string>();
        WithDesktopWallpaper(wallpaper =>
        {
            var monitors = Monitors(wallpaper, settings.AvoidDock);
            if (monitors.Count == 0) throw new InvalidOperationException("No display was found.");

            // Decode once per size: monitors of the same size share the downsampled image.
            var decoded = new Dictionary<int, SKImage>();
            var outputs = new List<(Monitor Monitor, string Path)>();
            try
            {
                foreach (var monitor in monitors)
                {
                    var size = monitor.Display.Size;
                    var maxSide = Math.Max(size.Width, size.Height) * 2;
                    if (!decoded.TryGetValue(maxSide, out var image))
                    {
                        image = ImageInspector.Decode(imageFile, maxSide) ?? throw SourceException.UnsupportedImage();
                        decoded[maxSide] = image;
                    }
                    using var rendered = WallpaperRenderer.Render(image, monitor.Display, options) ?? throw SourceException.UnsupportedImage();
                    // A fresh file name each time, so nothing serves a stale cached copy.
                    var name = Guid.NewGuid().ToString("D").ToUpperInvariant() + ".jpg";
                    var output = Path.Combine(Directory, name);
                    System.IO.Directory.CreateDirectory(Directory);
                    WallpaperRenderer.WriteJpeg(rendered, output);
                    outputs.Add((monitor, output));
                    written.Add(name);
                }
            }
            finally
            {
                foreach (var image in decoded.Values) image.Dispose();
            }

            if (!dryRun)
            {
                wallpaper.SetPosition(DesktopWallpaperPosition.Fill);
                foreach (var (monitor, path) in outputs) wallpaper.SetWallpaper(monitor.Id, path);
            }
        });
        CleanUp(written.ToHashSet(StringComparer.OrdinalIgnoreCase));
        return written;
    }

    /// <summary>Removes rendered wallpapers that are no longer on screen.</summary>
    public void CleanUp(IReadOnlySet<string> keeping)
    {
        string[] files;
        try { files = System.IO.Directory.GetFiles(Directory); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in files)
        {
            if (keeping.Contains(Path.GetFileName(file))) continue;
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>A small render for the live preview in Settings › Artwork: no top inset on Windows (the menu-bar
    /// toggle is hidden), a 7 % taskbar when "Keep clear of the taskbar" is on, and the shadow scaled to a 1440-wide screen.</summary>
    public static SKImage? RenderPreview(SKImage image, PixelSize size, ArtworkPalette palette, AppSettings settings, bool dark)
    {
        settings = settings.ForRendering;
        var display = new WallpaperRenderer.Display(
            size,
            TopInset: 0,
            BottomInset: settings.AvoidDock ? size.Height * 0.07 : 0,
            BackingScale: size.Width / 1440.0);
        var options = new WallpaperRenderer.Options(settings.WorkFit, settings.MatMargin,
            PaletteRules.MatColor(settings.MatStyle, palette.Edge, dark));
        return WallpaperRenderer.Render(image, display, options);
    }

    // MARK: Monitors

    /// <summary>The attached monitors in IDesktopWallpaper's order, at their physical pixel size.
    /// Insets: the taskbar at the bottom becomes the bottom inset when <paramref name="avoidDock"/> is on;
    /// a taskbar at the top always becomes the top inset (the menu-bar toggle is hidden on Windows).</summary>
    private static List<Monitor> Monitors(IDesktopWallpaper wallpaper, bool avoidDock)
    {
        var monitors = new List<Monitor>();
        var count = wallpaper.GetMonitorDevicePathCount();
        for (uint index = 0; index < count; index++)
        {
            string id;
            Win32.RECT rect;
            try
            {
                id = wallpaper.GetMonitorDevicePathAt(index);
                rect = wallpaper.GetMonitorRECT(id);
            }
            catch (COMException)
            {
                continue; // a monitor that is known but not attached
            }
            if (string.IsNullOrEmpty(id) || rect.Width <= 0 || rect.Height <= 0) continue;

            double topInset = 0, bottomInset = 0, scale = 1;
            var handle = Win32.MonitorFromRect(rect, Win32.MONITOR_DEFAULTTONEAREST);
            if (handle != 0)
            {
                var info = new Win32.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Win32.MONITORINFO>() };
                if (Win32.GetMonitorInfo(handle, ref info))
                {
                    topInset = Math.Max(0, info.rcWork.Top - info.rcMonitor.Top);
                    if (avoidDock) bottomInset = Math.Max(0, info.rcMonitor.Bottom - info.rcWork.Bottom);
                }
                if (Win32.GetDpiForMonitor(handle, Win32.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0) scale = dpiX / 96.0;
            }
            var display = new WallpaperRenderer.Display(new PixelSize(rect.Width, rect.Height), topInset, bottomInset, scale);
            monitors.Add(new Monitor(id, display));
        }
        return monitors;
    }

    /// <summary>Creates the shell's DesktopWallpaper object for one batch of calls and releases it afterwards.</summary>
    private static void WithDesktopWallpaper(Action<IDesktopWallpaper> body)
    {
        var wallpaper = (IDesktopWallpaper)new DesktopWallpaperClass();
        try
        {
            body(wallpaper);
        }
        finally
        {
            Marshal.FinalReleaseComObject(wallpaper);
        }
    }

    // MARK: COM

    private enum DesktopWallpaperPosition
    {
        Center = 0,
        Tile = 1,
        Stretch = 2,
        Fit = 3,
        Fill = 4,
        Span = 5,
    }

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);

        uint GetMonitorDevicePathCount();

        Win32.RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

        void SetBackgroundColor(uint color);

        uint GetBackgroundColor();

        void SetPosition(DesktopWallpaperPosition position);

        DesktopWallpaperPosition GetPosition();

        void SetSlideshow(nint items);

        nint GetSlideshow();

        void SetSlideshowOptions(int options, uint slideshowTick);

        void GetSlideshowOptions(out int options, out uint slideshowTick);

        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, int direction);

        int GetStatus();

        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [ComImport]
    [Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass
    {
    }
}
