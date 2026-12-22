using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace ClubControl.Client.Native;

/// <summary>Finds the program a .lnk shortcut starts.</summary>
public static class ShortcutTarget
{
    /// <summary>The program behind a shortcut, the path itself for an .exe, or null (a .url, a broken shortcut, one to a folder).</summary>
    public static string? ProgramOf(string path)
    {
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return path;
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return null;

        object? link = null;
        try
        {
            link = new ShellLink();
            ((IPersistFile)link).Load(path, 0);

            var target = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.ToString().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target.ToString() : null;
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

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // Only the first method of the real interface is needed, so the rest is left out.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxLength, IntPtr findData, uint flags);
    }
}
