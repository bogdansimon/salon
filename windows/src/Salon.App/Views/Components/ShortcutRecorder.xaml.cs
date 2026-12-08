using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Salon.Core.Storage;
using Windows.System;
using Windows.UI.Core;

namespace Salon.App.Views.Components;

/// <summary>The Next work shortcut recorder (Swift's ShortcutRecorder). A shortcut must include Ctrl, Alt or
/// Win; Shift alone is not enough, so a plain key never becomes global. Esc cancels, Delete or Backspace clears.
/// The Win key is <see cref="ShortcutModifiers.Command"/> and Alt is <see cref="ShortcutModifiers.Option"/>;
/// the key code is the Windows virtual-key code.</summary>
public sealed partial class ShortcutRecorder : UserControl
{
    private GlobalShortcut? _shortcut;
    private bool _recording;

    public ShortcutRecorder()
    {
        InitializeComponent();
        RecordButton.Click += (_, _) => { if (_recording) Stop(cancelled: true); else Start(); };
        ClearButton.Click += (_, _) => Commit(null);
        PreviewKeyDown += OnPreviewKeyDown;
        RecordButton.LostFocus += (_, _) => { if (_recording) Stop(cancelled: true); };
        Render();
    }

    /// <summary>A new shortcut was recorded, or it was cleared (null).</summary>
    public event EventHandler<GlobalShortcut?>? ShortcutChanged;

    /// <summary>Recording started (true) or ended (false). The page unregisters the hotkey while recording,
    /// so pressing the current shortcut reaches the recorder instead of hanging a new work.</summary>
    public event EventHandler<bool>? RecordingChanged;

    public GlobalShortcut? Shortcut
    {
        get => _shortcut;
        set
        {
            _shortcut = value;
            if (!_recording) Render();
        }
    }

    private void Start()
    {
        _recording = true;
        Render();
        RecordingChanged?.Invoke(this, true);
    }

    private void Stop(bool cancelled)
    {
        if (!_recording) return;
        _recording = false;
        Render();
        RecordingChanged?.Invoke(this, false);
        _ = cancelled;
    }

    private void Commit(GlobalShortcut? shortcut)
    {
        _shortcut = shortcut;
        var wasRecording = _recording;
        _recording = false;
        Render();
        if (wasRecording) RecordingChanged?.Invoke(this, false);
        ShortcutChanged?.Invoke(this, shortcut);
    }

    private void Render()
    {
        RecordButton.Content = _recording ? "Type shortcut…" : _shortcut?.DisplayString ?? "Record Shortcut";
        ClearButton.Visibility = _shortcut is not null && !_recording ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        var key = e.Key;
        switch (key)
        {
            case VirtualKey.Escape:
                Stop(cancelled: true);
                return;
            case VirtualKey.Back or VirtualKey.Delete:
                Commit(null);
                return;
            case VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
                or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
                or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
                or VirtualKey.LeftWindows or VirtualKey.RightWindows:
                return; // wait for the key itself
        }

        var modifiers = ShortcutModifiers.None;
        if (IsDown(VirtualKey.Control)) modifiers |= ShortcutModifiers.Control;
        if (IsDown(VirtualKey.Menu)) modifiers |= ShortcutModifiers.Option;
        if (IsDown(VirtualKey.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) modifiers |= ShortcutModifiers.Command;
        // Must include Ctrl, Alt or Win.
        if ((modifiers & ~ShortcutModifiers.Shift) == ShortcutModifiers.None) return;
        if (KeyName(key) is not { } name) return;
        Commit(new GlobalShortcut((int)key, name, modifiers));
    }

    private static bool IsDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

    /// <summary>The key's label: "N", "5", "F5", "Space", …; null for keys that can't be a shortcut.</summary>
    private static string? KeyName(VirtualKey key)
    {
        var code = (int)key;
        if (code is >= 0x41 and <= 0x5A) return ((char)code).ToString();          // A–Z
        if (code is >= 0x30 and <= 0x39) return ((char)code).ToString();          // 0–9
        if (code is >= 0x60 and <= 0x69) return "Num" + (code - 0x60);            // numpad 0–9
        if (code is >= 0x70 and <= 0x87) return "F" + (code - 0x6F);              // F1–F24
        return key switch
        {
            VirtualKey.Space => "Space",
            VirtualKey.Enter => "Enter",
            VirtualKey.Tab => "Tab",
            VirtualKey.Left => "Left",
            VirtualKey.Right => "Right",
            VirtualKey.Up => "Up",
            VirtualKey.Down => "Down",
            VirtualKey.Home => "Home",
            VirtualKey.End => "End",
            VirtualKey.PageUp => "PageUp",
            VirtualKey.PageDown => "PageDown",
            VirtualKey.Insert => "Insert",
            _ => code switch
            {
                0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/",
                0xC0 => "`", 0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
                _ => null,
            },
        };
    }
}
