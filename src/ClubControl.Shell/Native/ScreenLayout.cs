using System;
using System.Runtime.InteropServices;

namespace ClubControl.Shell.Native;

/// <summary>What explorer normally tells Windows about the desktop: where windows may go, and what happens to minimised ones.</summary>
public static class ScreenLayout
{
    private const int SpiSetWorkArea = 0x002F, SpiGetMinimizedMetrics = 0x002B, SpiSetMinimizedMetrics = 0x002C;
    private const int SendChange = 0x02;
    private const int ArrangeHide = 0x0008;

    /// <summary>Minimised windows disappear (the bar brings them back). Without explorer, Windows would leave little title bars on the screen.</summary>
    public static void HideMinimizedWindows()
    {
        var metrics = new MinimizedMetrics { Size = Marshal.SizeOf<MinimizedMetrics>() };
        SystemParametersInfo(SpiGetMinimizedMetrics, metrics.Size, ref metrics, 0);
        metrics.Arrange |= ArrangeHide;
        SystemParametersInfo(SpiSetMinimizedMetrics, metrics.Size, ref metrics, 0);
    }

    /// <summary>Maximised windows end above the bar. In real pixels of the main monitor.</summary>
    public static void ReserveBottom(int screenWidth, int screenHeight, int barHeight)
    {
        var area = new Rect { Right = screenWidth, Bottom = screenHeight - barHeight };
        SystemParametersInfo(SpiSetWorkArea, 0, ref area, SendChange);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinimizedMetrics { public int Size, Width, HorizontalGap, VerticalGap, Arrange; }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(int action, int parameter, ref Rect value, int flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(int action, int parameter, ref MinimizedMetrics value, int flags);
}
