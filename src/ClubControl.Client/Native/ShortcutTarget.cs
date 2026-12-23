using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using ClubControl.Shared;

namespace ClubControl.Client.Native;

/// <summary>What a shortcut starts: the program, the folder it is started in ("Start in", may be empty) and its arguments.</summary>
public sealed record ShortcutInfo(string Program, string StartIn, string Arguments);

/// <summary>Finds the program a .lnk shortcut starts.</summary>
public static class ShortcutTarget
{
    /// <summary>The program behind a shortcut, the path itself for an .exe or a script, or null (a .url, a broken shortcut, one to a folder).</summary>
    public static string? ProgramOf(string path) => Read(path)?.Program;

    /// <summary>Everything about what this file starts; null in the same cases as <see cref="ProgramOf"/>.</summary>
    public static ShortcutInfo? Read(string path)
    {
        if (IsProgram(path))
            return new ShortcutInfo(path, "", "");
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return null;

        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(path, 0);
            var shortcut = (IShellLinkW)link;

            var target = new StringBuilder(1024);
            shortcut.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            if (!IsProgram(target.ToString()))
                return null;

            var startIn = new StringBuilder(1024);
            shortcut.GetWorkingDirectory(startIn, startIn.Capacity);
            var arguments = new StringBuilder(1024);
            shortcut.GetArguments(arguments, arguments.Capacity);
            return new ShortcutInfo(target.ToString(), startIn.ToString(), arguments.ToString());
        }
        catch (Exception)
        {
            return null; // damaged shortcut
        }
        finally
        {
            if (link is not null)
                Marshal.ReleaseComObject(link);
        }
    }

    private static bool IsProgram(string path) => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || ScriptFile.Is(path);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // Windows finds these methods by their place in the list, so the ones not used here must stay, in this order. The real
    // interface has more after the last one.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxLength, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int maxLength);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int maxLength);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int maxLength);
    }
}
