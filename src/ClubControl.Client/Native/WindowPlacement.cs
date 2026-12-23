using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ClubControl.Client.Native;

/// <summary>Puts a window exactly over one monitor.</summary>
public static class WindowPlacement
{
    private const int NoActivate = 0x0010, NoZOrder = 0x0004;

    /// <summary>
    /// Call it in OnSourceInitialized. The place is given in real pixels: Left/Top/Width/Height would be too large on a monitor with
    /// scaling (125 %), and the bottom of the window would be off the screen.
    /// </summary>
    public static void Cover(Window window, System.Drawing.Rectangle monitor) =>
        SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, monitor.Left, monitor.Top, monitor.Width, monitor.Height, NoActivate | NoZOrder);

    /// <summary>
    /// Every window has a hidden menu (Alt+Space) with "Move" and "Close" in it, also one without a title bar. Call it in
    /// OnSourceInitialized of a window the player must not be able to put away.
    /// </summary>
    public static void RemoveWindowMenu(Window window)
    {
        const int style = -16, systemMenu = 0x80000;
        var handle = new WindowInteropHelper(window).Handle;
        SetWindowLong(handle, style, GetWindowLong(handle, style) & ~systemMenu);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);
}
