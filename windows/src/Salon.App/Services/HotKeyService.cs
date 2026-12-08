using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Salon.Core.Storage;

namespace Salon.App.Services;

/// <summary>A system-wide hot key through <c>RegisterHotKey</c> on a message-only window: works from any app
/// and needs no special permission. Port of <c>HotKeyCenter</c>. Create and use it on the UI thread
/// (the window's messages arrive through the UI thread's message loop).</summary>
public sealed unsafe partial class HotKeyService : IDisposable
{
    private const string WindowClassName = "SalonHotKeyWindow";
    private const int HotKeyId = 0x534E; // "SN"
    private const uint WM_HOTKEY = 0x0312;
    private const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    /// <summary>The window procedure is a static function pointer; it finds the service through this.</summary>
    private static HotKeyService? current;
    private static bool classRegistered;

    private readonly DispatcherQueue dispatcher;
    private nint window;
    private bool registered;

    public HotKeyService(DispatcherQueue dispatcher)
    {
        this.dispatcher = dispatcher;
        current = this;
        window = CreateMessageWindow();
    }

    /// <summary>Raised on the UI thread when the shortcut is pressed.</summary>
    public event EventHandler? Pressed;

    /// <summary>Replaces the registered shortcut (null: none). Returns null on success, or the message for the
    /// Settings error line ("Another app is using Ctrl+Alt+Win+N.").</summary>
    public string? Register(GlobalShortcut? shortcut)
    {
        Unregister();
        if (shortcut is null) return null;
        if (window == 0) return $"Couldn’t register {shortcut.DisplayString}.";
        if (Win32.RegisterHotKey(window, HotKeyId, Modifiers(shortcut.Modifiers) | MOD_NOREPEAT, (uint)shortcut.KeyCode))
        {
            registered = true;
            return null;
        }
        var error = Marshal.GetLastPInvokeError();
        return error == ERROR_HOTKEY_ALREADY_REGISTERED
            ? $"Another app is using {shortcut.DisplayString}."
            : $"Couldn’t register {shortcut.DisplayString}.";
    }

    public void Unregister()
    {
        if (registered && window != 0) Win32.UnregisterHotKey(window, HotKeyId);
        registered = false;
    }

    /// <summary>Core's modifier bits to RegisterHotKey's: command is the Win key, option is Alt.</summary>
    internal static uint Modifiers(ShortcutModifiers modifiers)
    {
        uint flags = 0;
        if (modifiers.HasFlag(ShortcutModifiers.Command)) flags |= MOD_WIN;
        if (modifiers.HasFlag(ShortcutModifiers.Option)) flags |= MOD_ALT;
        if (modifiers.HasFlag(ShortcutModifiers.Control)) flags |= MOD_CONTROL;
        if (modifiers.HasFlag(ShortcutModifiers.Shift)) flags |= MOD_SHIFT;
        return flags;
    }

    private static nint CreateMessageWindow()
    {
        var instance = Win32.GetModuleHandle(null);
        fixed (char* name = WindowClassName)
        {
            if (!classRegistered)
            {
                var windowClass = new Win32.WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(Win32.WNDCLASSEXW),
                    lpfnWndProc = &WindowProc,
                    hInstance = instance,
                    lpszClassName = name,
                };
                // A zero atom with ERROR_CLASS_ALREADY_EXISTS is fine: the class is there either way.
                Win32.RegisterClassEx(&windowClass);
                classRegistered = true;
            }
            var hwnd = Win32.CreateWindowEx(0, name, name, 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, 0, instance, 0);
            if (hwnd == 0) Trace.TraceWarning($"Salon: couldn’t create the hot-key window (error {Marshal.GetLastPInvokeError()}).");
            return hwnd;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (message == WM_HOTKEY && wParam == HotKeyId)
        {
            try
            {
                current?.OnHotKey();
            }
            catch (Exception error)
            {
                // Never let an exception cross back into native code.
                Trace.TraceWarning($"Salon: hot key handler failed: {error.Message}");
            }
            return 0;
        }
        return Win32.DefWindowProc(hwnd, message, wParam, lParam);
    }

    /// <summary>Handled after the window procedure returns, so the model never runs inside it.</summary>
    private void OnHotKey() => dispatcher.TryEnqueue(() => Pressed?.Invoke(this, EventArgs.Empty));

    public void Dispose()
    {
        Unregister();
        if (window != 0)
        {
            Win32.DestroyWindow(window);
            window = 0;
        }
        if (current == this) current = null;
        Pressed = null;
    }
}
