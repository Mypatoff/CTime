using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClubControl.Client.Native;

/// <summary>Writes everything Windows still keeps in memory for a disk onto it. Needs administrator rights; without them nothing happens.</summary>
public static class DiskFlush
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlushFileBuffers(SafeFileHandle file);

    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x3;
    private const uint OpenExisting = 3;

    public static void Run(string pathOnDisk)
    {
        var drive = Path.GetPathRoot(pathOnDisk)!.TrimEnd('\\');
        using var volume = CreateFileW($@"\\.\{drive}", GenericWrite, ShareReadWrite, 0, OpenExisting, 0, 0);
        if (!volume.IsInvalid)
            FlushFileBuffers(volume);
    }
}
