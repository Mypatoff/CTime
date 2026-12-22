using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using ClubControl.Client.Services;

namespace ClubControl.Client.Native;

/// <summary>
/// Ctrl+Shift+F12 while a player is playing. Windows itself watches for the keys (RegisterHotKey) and tells us only about them.
/// The keyboard hook of the lock screen would see every key press of the game first, which can make a game feel slow.
/// </summary>
public sealed class SessionHotkey : IDisposable
{
    private const int HotkeyId = 1;
    private const int WmHotkey = 0x0312;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkF12 = 0x7B;
    private static readonly IntPtr MessageOnlyWindow = new(-3);

    private readonly HwndSource _window;
    private readonly Action _pressed;

    private SessionHotkey(Action pressed)
    {
        _pressed = pressed;
        _window = new HwndSource(new HwndSourceParameters("ClubControl.SessionHotkey") { ParentWindow = MessageOnlyWindow, WindowStyle = 0 });
        _window.AddHook(OnMessage);
    }

    /// <summary>Call on the UI thread. Null when Windows refuses, for example because another program already uses these keys.</summary>
    public static SessionHotkey? TryRegister(Action pressed)
    {
        var hotkey = new SessionHotkey(pressed);
        if (RegisterHotKey(hotkey._window.Handle, HotkeyId, ModControl | ModShift | ModNoRepeat, VkF12))
            return hotkey;

        ClientLog.ErrorThrottled("SessionHotkey.TryRegister", new Win32Exception(Marshal.GetLastWin32Error()));
        hotkey._window.Dispose();
        return null;
    }

    public void Dispose()
    {
        UnregisterHotKey(_window.Handle, HotkeyId);
        _window.Dispose();
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey)
        {
            handled = true;
            _pressed();
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
