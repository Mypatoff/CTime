namespace ClubControl.Shared.Games;

/// <summary>One game in the games folder of a PC, as shown in the "Send games" window.</summary>
public sealed record GameInfo(string Name, long Bytes, int FileCount, List<string> Shortcuts);

/// <summary>
/// A folder with games (see <see cref="GameRoots"/>): every folder directly in it is one game. Names that come from another PC are checked here before they
/// are used as a path, so a file can never land outside the game's own folder.
/// </summary>
public static class GameFolder
{
    public const string Root = @"C:\Games";

    /// <summary>Files of a game that is not complete yet wait in here, so a half copied game never replaces a working one.</summary>
    public const string IncomingName = ".ctime-incoming";

    private static readonly char[] Forbidden = ['<', '>', ':', '"', '|', '?', '*', '\\', '/'];
    private static readonly string[] Devices = ["CON", "PRN", "AUX", "NUL"];

    /// <summary>A name Windows accepts as one file or folder, and nothing else: no "..", no drive, no device like "NUL".</summary>
    public static bool IsSafeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.EndsWith('.') || name.EndsWith(' '))
            return false;
        if (name.Any(c => c < 32) || name.IndexOfAny(Forbidden) >= 0)
            return false;

        var stem = name.Split('.')[0].TrimEnd();
        var isPort = stem.Length == 4 && char.IsDigit(stem[3])
            && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
        return !isPort && !Devices.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A game's folder name. Names that start with a dot are CTime's own (<see cref="IncomingName"/>).</summary>
    public static bool IsGameName(string? name) => IsSafeName(name) && !name!.StartsWith('.');

    /// <summary>A path inside a game, written with "/" ("maps/de_dust2.bsp").</summary>
    public static bool IsSafePath(string? path) => !string.IsNullOrEmpty(path) && path.Split('/').All(IsSafeName);

    /// <summary>The real path of a checked name or path below <paramref name="folder"/>.</summary>
    public static string PathIn(string folder, string safePath)
    {
        if (!IsSafePath(safePath))
            throw new ArgumentException($"Not a safe path: {safePath}");

        return Path.Combine(folder, safePath.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Throws when the games folder or anything on the way down to <paramref name="path"/> is a link (junction) to another place.
    /// The client works with administrator rights, so a link made by a player would let it write or delete anywhere.
    /// </summary>
    public static void RefuseLinks(string root, string path)
    {
        var part = root;
        RefuseLink(part);
        foreach (var name in Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).Where(name => name != "."))
        {
            part = Path.Combine(part, name);
            RefuseLink(part);
        }
    }

    private static void RefuseLink(string path)
    {
        if (IsLink(path))
            throw new IOException($"{path} is a link to another place.");
    }

    private static bool IsLink(string path) =>
        new FileInfo(path).Attributes is var found && found != (FileAttributes)(-1) && found.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>
    /// Throws when something in this game is only a link to another place. It would be left out of the copy, and the game would
    /// arrive without it and not start - and nobody would know why.
    /// </summary>
    public static void RefuseLinksIn(DirectoryInfo game)
    {
        foreach (var folder in game.EnumerateDirectories("*", AllBelow).Prepend(game))
        {
            if (folder.EnumerateFileSystemInfos("*", LinksToo).FirstOrDefault(entry => entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) is { } link)
                RefuseLink(link.FullName);
        }
    }

    /// <summary>The games in one folder with their size, by name. Their ids are <paramref name="prefix"/> and the folder's name.</summary>
    public static List<GameInfo> List(string root, string prefix, Func<string, bool> isGame, Func<string, List<string>> shortcutsOf)
    {
        if (!Directory.Exists(root))
            return new List<GameInfo>();

        return new DirectoryInfo(root).EnumerateDirectories("*", TopLevel)
            .Where(folder => isGame(folder.Name))
            .OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase)
            .Select(folder =>
            {
                long bytes = 0;
                var files = 0;
                foreach (var file in folder.EnumerateFiles("*", AllBelow))
                {
                    bytes += file.Length;
                    files++;
                }

                return new GameInfo(prefix + folder.Name, bytes, files, shortcutsOf(prefix + folder.Name));
            })
            .Where(game => game.FileCount > 0)
            .ToList();
    }

    // Links to other folders are left out: they could lead anywhere, or in a circle. Hidden files belong to the game.
    internal static readonly EnumerationOptions TopLevel = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
    private static readonly EnumerationOptions LinksToo = new() { AttributesToSkip = 0, IgnoreInaccessible = true };
    internal static readonly EnumerationOptions AllBelow = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true, RecurseSubdirectories = true,
    };
}
