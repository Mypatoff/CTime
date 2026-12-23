namespace ClubControl.Shared;

/// <summary>One game on the game screen: the name under the icon and the shortcut or program that starts it.</summary>
public sealed record GameEntry(string Name, string Path, bool OnDesktop = false);

/// <summary>
/// Turns the shortcut files found on a PC into the list staff choose games from. Pure logic (no disk access), so it is
/// unit-tested. Paths are cut by hand and not with System.IO.Path, so Windows paths also work where the tests run.
/// </summary>
public static class GameEntries
{
    private static readonly string[] Extensions = { ".lnk", ".url", ".exe", ".bat", ".cmd" };

    /// <summary>"Counter-Strike 2.lnk" becomes "Counter-Strike 2".</summary>
    public static string NameOf(string path)
    {
        var file = WindowsPath.FileName(path);
        var dot = file.LastIndexOf('.');
        return dot > 0 ? file[..dot] : file;
    }

    /// <summary>True for a file that can be started from the game screen and is not an uninstaller.</summary>
    public static bool IsLaunchable(string path)
    {
        var file = WindowsPath.FileName(path);
        return Extensions.Any(e => file.Length > e.Length && file.EndsWith(e, StringComparison.OrdinalIgnoreCase))
            && !file.Contains("uninstall", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Everything staff can choose from, sorted by name. A name that is both on the desktop and in the Start Menu (Steam often
    /// is) is listed once, as the desktop one.
    /// </summary>
    public static List<GameEntry> Build(IEnumerable<string> desktopFiles, IEnumerable<string> startMenuFiles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        return desktopFiles.Select(f => (File: f, OnDesktop: true))
            .Concat(startMenuFiles.Select(f => (File: f, OnDesktop: false)))
            .Where(f => IsLaunchable(f.File) && seen.Add(NameOf(f.File)))
            .Select(f => new GameEntry(NameOf(f.File), f.File, f.OnDesktop))
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The folder a game must be started in. Old games (CS 1.6) look for their files, such as the maps, from there. A shortcut
    /// whose "Start in" is empty or gone would pass on the game screen's own folder, so then it is the folder of the program.
    /// </summary>
    /// <param name="startIn">"Start in" of the shortcut, or null.</param>
    /// <param name="program">The program that gets started, or null when it is not known (a Steam link).</param>
    public static string StartFolder(string? startIn, string? program, Func<string, bool> folderExists)
    {
        var folder = Environment.ExpandEnvironmentVariables(startIn ?? "").Trim().Trim('"');
        if (folder.Length > 0 && folderExists(folder))
            return folder;

        var own = program is null ? "" : WindowsPath.Folder(program);
        return own.EndsWith(':') ? own + "\\" : own; // "C:" alone would mean the current folder of that drive
    }

    /// <summary>
    /// The address inside a .url shortcut ("steam://rungameid/730"), or null. A web address would open a browser, which the
    /// game screen closes at once - see <see cref="OpensBrowser"/>.
    /// </summary>
    public static string? UrlOf(string? urlFileText) =>
        urlFileText?.Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..];

    public static bool OpensBrowser(string? url) =>
        url is null
        || url.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
}
