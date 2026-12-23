using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ClubControl.Client.Native;

public readonly record struct TopWindow(IntPtr Handle, int ProcessId, string ClassName, string Title, bool IsMinimized);

/// <summary>Looks at the windows on the screen: which are open, which one covers everything. Also compiled into the game screen program.</summary>
public static class TopWindows
{
    // WPF names its windows "HwndWrapper[<program>;...".
    private const string GameScreenClass = "HwndWrapper[ClubControl.Shell";
    private const string ClientClass = "HwndWrapper[ClubControl.Client";

    /// <summary>
    /// WPF puts the name of the thread into the class too. The web window is the same program as the game screen, but for everybody
    /// here it is a window like that of any other program; its thread has this name.
    /// </summary>
    public const string WebWindowThread = "Web";

    /// <summary>The normal Windows desktop with its taskbar is there (explorer.exe runs as the shell, not only as a folder window).</summary>
    public static bool IsDesktopOpen() => FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;

    public static bool IsWebWindow(string className) => className.StartsWith($"{GameScreenClass};{WebWindowThread};", StringComparison.Ordinal);

    private static bool IsGameScreen(string className) => className.StartsWith(GameScreenClass, StringComparison.Ordinal) && !IsWebWindow(className);

    /// <summary>What the hidden "Exit Explorer" item of the taskbar menu does: the desktop ends itself.</summary>
    public static void AskDesktopToExit()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar != IntPtr.Zero)
            PostMessage(taskbar, WmExitExplorer, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>All visible top-level windows, front to back.</summary>
    public static List<TopWindow> Visible()
    {
        var result = new List<TopWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd))
            {
                GetWindowThreadProcessId(hwnd, out var processId);
                result.Add(new TopWindow(hwnd, processId, ClassNameOf(hwnd), TitleOf(hwnd), IsIconic(hwnd)));
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>True when the window in front covers a whole monitor (a game, a video) and is not the desktop itself.</summary>
    public static bool IsFullScreenProgramInFront()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return false;

        var className = ClassNameOf(hwnd);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" || IsGameScreen(className))
            return false; // the desktop, the taskbar and the game screen can be "full screen" too

        return CoversMonitor(hwnd);
    }

    /// <summary>
    /// The player looks at the game screen: it is in front, or no program is. The client's own small windows (timer, notices) do not
    /// count as something in front of it.
    /// </summary>
    public static bool IsGameScreenInFront()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return true;

        var className = ClassNameOf(hwnd);
        return IsGameScreen(className) || className.StartsWith(ClientClass, StringComparison.Ordinal);
    }

    /// <summary>The client's lock screen is showing. Its password window may be in front of it, so all windows are looked at.</summary>
    public static bool IsLockScreenUp()
    {
        foreach (var window in Visible())
        {
            if (window.ClassName.StartsWith(ClientClass, StringComparison.Ordinal) && CoversMonitor(window.Handle))
                return true;
        }
        return false;
    }

    /// <summary>Closes explorer's folder windows the way their X button does. explorer.exe itself is never ended.</summary>
    public static void CloseFolderWindows(IEnumerable<TopWindow> windows)
    {
        foreach (var window in windows)
        {
            if (window.ClassName is "CabinetWClass" or "ExploreWClass")
                PostMessage(window.Handle, WmClose, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Closes Windows' own dialogs ("Open file", "Save as") of these programs. They show the whole disk.</summary>
    public static void CloseDialogs(Func<int, bool> isTheirs)
    {
        foreach (var window in Visible())
        {
            if (window.ClassName == "#32770" && isTheirs(window.ProcessId))
                PostMessage(window.Handle, WmClose, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static bool CoversMonitor(IntPtr hwnd)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetWindowRect(hwnd, out var window)
            && GetMonitorInfo(MonitorFromWindow(hwnd, 2 /* nearest */), ref info)
            && window.Left <= info.Monitor.Left && window.Top <= info.Monitor.Top
            && window.Right >= info.Monitor.Right && window.Bottom >= info.Monitor.Bottom;
    }

    private static string ClassNameOf(IntPtr hwnd)
    {
        var text = new StringBuilder(128);
        GetClassName(hwnd, text, text.Capacity);
        return text.ToString();
    }

    private static string TitleOf(IntPtr hwnd)
    {
        var text = new StringBuilder(256);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    private const int WmClose = 0x0010;
    private const int WmExitExplorer = 0x05B4; // WM_USER + 436; not documented by Microsoft

    private delegate bool EnumWindowsCallback(IntPtr hwnd, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public int Flags; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hwnd, out int processId);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
}
