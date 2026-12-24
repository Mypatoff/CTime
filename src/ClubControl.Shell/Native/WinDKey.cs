using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using ClubControl.Client.Services;

namespace ClubControl.Shell.Native;

/// <summary>
/// Win+D. The key belongs to explorer.exe, which does not run here, so the game screen takes it over. It must give it back before the
/// real desktop starts (a repair), or explorer would not get it.
/// </summary>
public sealed class WinDKey : IDisposable
{
    private const int HotkeyId = 1;
    private const int WmHotkey = 0x0312;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkD = 0x44;
    private static readonly IntPtr MessageOnlyWindow = new(-3);

    private readonly HwndSource _window;
    private readonly Action _pressed;

    private WinDKey(Action pressed)
    {
        _pressed = pressed;
        _window = new HwndSource(new HwndSourceParameters("ClubControl.WinDKey") { ParentWindow = MessageOnlyWindow, WindowStyle = 0 });
        _window.AddHook(OnMessage);
    }

    /// <summary>Call on the UI thread. Null when Windows refuses, for example because another program already uses these keys.</summary>
    public static WinDKey? TryRegister(Action pressed)
    {
        var key = new WinDKey(pressed);
        if (RegisterHotKey(key._window.Handle, HotkeyId, ModWin | ModNoRepeat, VkD))
            return key;

        ClientLog.Error("WinDKey.TryRegister", new Win32Exception(Marshal.GetLastWin32Error()));
        key._window.Dispose();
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
