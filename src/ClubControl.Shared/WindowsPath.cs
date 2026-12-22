namespace ClubControl.Shared;

/// <summary>Small path helpers that treat a path as a Windows path on every OS (System.IO.Path does not split "\" on Linux, where the tests run).</summary>
public static class WindowsPath
{
    public static string FileName(string path) => path[(LastSlash(path) + 1)..];

    /// <summary>The folder of a file, without a slash at the end; "" when there is none.</summary>
    public static string Folder(string path)
    {
        var slash = LastSlash(path);
        return slash < 0 ? "" : path[..slash];
    }

    /// <summary>One spelling per folder: "\" only, none at the end ("E:\" becomes "E:").</summary>
    public static string Normalize(string path) => path.Trim().Replace('/', '\\').TrimEnd('\\');

    /// <summary>Is <paramref name="path"/> this folder itself, or anything below it? "C:\Games2" is not inside "C:\Games".</summary>
    public static bool IsInside(string path, string folder)
    {
        path = Normalize(path);
        folder = Normalize(folder);
        return folder.Length > 0
            && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (path.Length == folder.Length || path[folder.Length] == '\\');
    }

    private static int LastSlash(string path) => path.LastIndexOfAny(['\\', '/']);
}
