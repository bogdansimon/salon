using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Salon.App.Themes;
using Windows.Graphics;

namespace Salon.App.Views.Components;

/// <summary>Window plumbing shared by the Card, Collection and Settings windows.</summary>
internal static class WindowHelpers
{
    public static IntPtr Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    /// <summary>The window's DPI scale (1.0 at 96 DPI).</summary>
    public static double Scale(Window window)
    {
        var dpi = UiNative.GetDpiForWindow(Handle(window));
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>The DPI scale of a display area's monitor.</summary>
    public static double Scale(DisplayArea display)
    {
        var monitor = Win32Interop.GetMonitorFromDisplayId(display.DisplayId);
        return UiNative.GetDpiForMonitor(monitor, UiNative.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
    }

    /// <summary>Sizes a window in device-independent pixels and centres it on the work area of its display.</summary>
    public static void ResizeAndCenter(Window window, double width, double height)
    {
        var display = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary);
        var scale = Scale(display);
        var work = display.WorkArea;
        var w = Math.Min((int)Math.Round(width * scale), work.Width);
        var h = Math.Min((int)Math.Round(height * scale), work.Height);
        window.AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
    }

    /// <summary>The app icon in the title bar and taskbar, when the file is in the package.</summary>
    public static void SetIcon(Window window)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(path)) window.AppWindow.SetIcon(path);
    }

    /// <summary>Colours the standard title bar with the chrome token, so it sits with the paper below it.
    /// Called again when the theme changes.</summary>
    public static void ColorTitleBar(Window window, FrameworkElement root)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var dark = Accent.IsDark(root);
        var chrome = Tokens.ThemeColor("SalonChromeColor", dark);
        var ink = Tokens.ThemeColor("SalonInkColor", dark);
        var ink3 = Tokens.ThemeColor("SalonInk3Color", dark);
        var hover = Tokens.ThemeColor("SalonFillColor", dark);
        var bar = window.AppWindow.TitleBar;
        bar.BackgroundColor = chrome;
        bar.InactiveBackgroundColor = chrome;
        bar.ForegroundColor = ink;
        bar.InactiveForegroundColor = ink3;
        bar.ButtonBackgroundColor = chrome;
        bar.ButtonInactiveBackgroundColor = chrome;
        bar.ButtonForegroundColor = ink;
        bar.ButtonInactiveForegroundColor = ink3;
        bar.ButtonHoverBackgroundColor = hover;
        bar.ButtonHoverForegroundColor = ink;
        bar.ButtonPressedBackgroundColor = hover;
        bar.ButtonPressedForegroundColor = ink;
    }
}
