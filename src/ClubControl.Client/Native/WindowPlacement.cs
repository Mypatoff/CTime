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

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);
}
