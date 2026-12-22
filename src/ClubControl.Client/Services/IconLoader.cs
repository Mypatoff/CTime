using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ClubControl.Client.Services;

/// <summary>The icon Windows shows for a shortcut or program. Null when there is none. Call it on the UI thread.</summary>
public static class IconLoader
{
    private const uint ShgfiSysIconIndex = 0x4000;
    private const int ShilExtraLarge = 2; // 48 x 48
    private const int ShilJumbo = 4;      // 256 x 256
    private const int IldTransparent = 1;

    /// <summary>48 pixels.</summary>
    public static BitmapSource? Load(string path) => Load(path, ShilExtraLarge);

    /// <summary>256 pixels. If the program has no icon that large, Windows gives a small one in a corner of an empty picture.</summary>
    public static BitmapSource? LoadLarge(string path) => Load(path, ShilJumbo);

    private static BitmapSource? Load(string path, int size)
    {
        var icon = IntPtr.Zero;
        try
        {
            var info = new FileInfo();
            var imageListId = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            if (SHGetFileInfo(path, 0, ref info, Marshal.SizeOf<FileInfo>(), ShgfiSysIconIndex) == IntPtr.Zero
                || SHGetImageList(size, ref imageListId, out var imageList) != 0)
                return null;

            icon = ImageList_GetIcon(imageList, info.IconIndex, IldTransparent);
            if (icon == IntPtr.Zero)
                return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("IconLoader.Load", ex);
            return null;
        }
        finally
        {
            if (icon != IntPtr.Zero)
                DestroyIcon(icon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref FileInfo info, int size, uint flags);

    [DllImport("shell32.dll", EntryPoint = "#727")] // SHGetImageList: exported by number
    private static extern int SHGetImageList(int size, ref Guid interfaceId, out IntPtr imageList);

    [DllImport("comctl32.dll")] private static extern IntPtr ImageList_GetIcon(IntPtr imageList, int index, int flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
