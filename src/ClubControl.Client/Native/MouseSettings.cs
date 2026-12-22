using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ClubControl.Client.Native;

/// <summary>
/// Pointer speed (1-20) and acceleration. A player's change is never written to the Windows settings, so
/// <see cref="ResetToSaved"/> brings back what staff set in Windows. Compiled into both programs.
/// </summary>
public static class MouseSettings
{
    public const int MinSpeed = 1;
    public const int MaxSpeed = 20;
    private const int DefaultSpeed = 10;

    private const int SpiGetMouse = 0x0003, SpiSetMouse = 0x0004, SpiGetMouseSpeed = 0x0070, SpiSetMouseSpeed = 0x0071;

    public static (int Speed, bool Acceleration) Get()
    {
        var speed = DefaultSpeed;
        var mouse = new int[3];
        SystemParametersInfoGet(SpiGetMouseSpeed, 0, ref speed, 0);
        SystemParametersInfo(SpiGetMouse, 0, mouse, 0);
        return (speed, mouse[2] != 0);
    }

    public static void Set(int speed, bool acceleration)
    {
        // Two thresholds and the on/off switch: these are the values behind Windows' "Enhance pointer precision".
        SystemParametersInfo(SpiSetMouse, 0, acceleration ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 }, 0);
        SystemParametersInfoSet(SpiSetMouseSpeed, 0, new IntPtr(Math.Clamp(speed, MinSpeed, MaxSpeed)), 0);
    }

    /// <summary>For the next player: the values saved in Windows for this account.</summary>
    public static void ResetToSaved()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        Set(ReadNumber(key, "MouseSensitivity", DefaultSpeed), ReadNumber(key, "MouseSpeed", 1) != 0);
    }

    private static int ReadNumber(RegistryKey? key, string name, int fallback) =>
        int.TryParse(key?.GetValue(name) as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(int action, int parameter, [In, Out] int[] value, int flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfoGet(int action, int parameter, ref int value, int flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfoSet(int action, int parameter, IntPtr value, int flags);
}
