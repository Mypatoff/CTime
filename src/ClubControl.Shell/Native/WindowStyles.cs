using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ClubControl.Shell.Native;

/// <summary>Makes a WPF window behave like the desktop (always behind everything) or like the taskbar (never takes the keyboard from a game).</summary>
public static class WindowStyles
{
    private const int GwlStyle = -16, GwlExStyle = -20;
    private const int WindowMenu = 0x80000;       // Alt+Space: "Move" would push the game screen off the monitor
    private const int ToolWindow = 0x80;          // not in Alt+Tab
    private const int NoActivate = 0x08000000;
    private const int WmWindowPosChanging = 0x0046;
    private const int NoActivateFlag = 0x0010, NoZOrderFlag = 0x0004;
    private static readonly IntPtr Bottom = new(1);

    public static void MakeBar(Window window) => AddExStyle(new WindowInteropHelper(window).Handle, ToolWindow | NoActivate);

    /// <summary>Call it in OnSourceInitialized. The place is given in real pixels, so a second monitor with another scaling fits too.</summary>
    public static void MakeDesktop(Window window, System.Drawing.Rectangle bounds)
    {
        var handle = new WindowInteropHelper(window).Handle;
        AddExStyle(handle, ToolWindow);
        SetWindowLong(handle, GwlStyle, GetWindowLong(handle, GwlStyle) & ~WindowMenu);
        HwndSource.FromHwnd(handle)!.AddHook(StayAtBottom);
        SetWindowPos(handle, Bottom, bounds.Left, bounds.Top, bounds.Width, bounds.Height, NoActivateFlag);
    }

    /// <summary>Whatever wants to bring the window forward (a click on it, Alt+Tab) is changed to "behind all others".</summary>
    private static IntPtr StayAtBottom(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == WmWindowPosChanging)
        {
            var position = Marshal.PtrToStructure<WindowPosition>(l);
            position.InsertAfter = Bottom;
            position.Flags &= ~NoZOrderFlag;
            Marshal.StructureToPtr(position, l, false);
        }
        return IntPtr.Zero;
    }

    private static void AddExStyle(IntPtr handle, int style) =>
        SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | style);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition { public IntPtr Window, InsertAfter; public int X, Y, Width, Height, Flags; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);
}
