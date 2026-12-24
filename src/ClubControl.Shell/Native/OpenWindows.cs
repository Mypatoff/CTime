using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using ClubControl.Client.Native;

namespace ClubControl.Shell.Native;

/// <summary>The windows the bar has a button for, switching between them, and the keyboard language of the one in front.</summary>
public static class OpenWindows
{
    private const int GwOwner = 4, GwlExStyle = -20;
    private const int ToolWindow = 0x80, AppWindow = 0x40000;
    private const int DwmCloaked = 14;
    private const int ShowMinimize = 6, ShowRestore = 9;
    private const int WmInputLanguageChangeRequest = 0x0050;
    private static readonly IntPtr NextLanguage = new(2);

    /// <summary>The same windows Windows' own taskbar would show.</summary>
    public static List<TopWindow> List() => TopWindows.Visible().Where(IsOnTaskbar).ToList();

    public static IntPtr InFront => GetForegroundWindow();

    /// <summary>Like a click on the taskbar: brings the window to the front, or minimises it when it already is there.</summary>
    public static void Switch(IntPtr hwnd)
    {
        if (IsIconic(hwnd))
            ShowWindowAsync(hwnd, ShowRestore);
        else if (GetForegroundWindow() == hwnd)
        {
            ShowWindowAsync(hwnd, ShowMinimize);
            return;
        }

        SetForegroundWindow(hwnd);
    }

    /// <summary>Minimises every open window, so that the game screen shows. Returns them, the front one first.</summary>
    public static List<IntPtr> MinimizeAll()
    {
        var open = List().Where(window => !window.IsMinimized).Select(window => window.Handle).ToList();
        // Some games have a window without a title, which has no button on the bar.
        if (TopWindows.IsFullScreenProgramInFront() && !open.Contains(InFront))
            open.Insert(0, InFront);

        foreach (var hwnd in open)
            ShowWindowAsync(hwnd, ShowMinimize);
        return open;
    }

    /// <summary>Brings back what <see cref="MinimizeAll"/> returned. A window the player has closed or opened since is left alone.</summary>
    public static void Restore(IEnumerable<IntPtr> windows)
    {
        foreach (var hwnd in windows.Reverse()) // the front one last, so that it ends up in front
        {
            if (!IsIconic(hwnd))
                continue;

            ShowWindowAsync(hwnd, ShowRestore);
            SetForegroundWindow(hwnd);
        }
    }

    /// <summary>"EN", "RU", "UZ": the language the window in front types in.</summary>
    public static string KeyboardLanguage()
    {
        var thread = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        var languageId = (int)(GetKeyboardLayout(thread).ToInt64() & 0xFFFF);
        try
        {
            return CultureInfo.GetCultureInfo(languageId).TwoLetterISOLanguageName.ToUpperInvariant();
        }
        catch (Exception)
        {
            return "--"; // no window in front, or a language .NET does not know
        }
    }

    public static void NextKeyboardLanguage() =>
        PostMessage(GetForegroundWindow(), WmInputLanguageChangeRequest, NextLanguage, IntPtr.Zero);

    private static bool IsOnTaskbar(TopWindow window)
    {
        if (window.Title.Length == 0 || window.ProcessId == Environment.ProcessId
            || (window.ClassName.StartsWith("HwndWrapper[ClubControl.", StringComparison.Ordinal) && !TopWindows.IsWebWindow(window.ClassName)))
            return false;

        var style = GetWindowLong(window.Handle, GwlExStyle);
        if ((style & AppWindow) == 0 && ((style & ToolWindow) != 0 || GetWindow(window.Handle, GwOwner) != IntPtr.Zero))
            return false;

        // Windows apps that are asleep count as visible but are "cloaked".
        return DwmGetWindowAttribute(window.Handle, DwmCloaked, out var cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(int thread);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
