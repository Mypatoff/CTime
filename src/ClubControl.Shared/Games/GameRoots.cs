namespace ClubControl.Shared.Games;

/// <summary>
/// The folders games are looked for in: C:\Games and both Program Files. Orders, lists and the server's job know a game by its id:
/// the folder's name for one in C:\Games, "ProgramFiles:Name" or "ProgramFilesX86:Name" for the others. So a game arrives in the
/// same place it came from, two folders with one name never meet, and a client from before this refuses such an id (":" is in no
/// folder name) instead of putting the game into C:\Games.
/// </summary>
public sealed class GameRoots
{
    public const string ProgramFilesPrefix = "ProgramFiles:";
    public const string ProgramFilesX86Prefix = "ProgramFilesX86:";

    // What lives in Program Files and is not a game. CTime itself must never be replaced by another PC's copy.
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ClubControl", "CTime", "Common Files", "Internet Explorer", "ModifiableWindowsApps", "MSBuild", "Reference Assemblies",
        "dotnet", "Uninstall Information", "InstallShield Installation Information", "NVIDIA Corporation", "AMD", "Intel", "Realtek",
    };

    private readonly string? _ownFolder;

    /// <summary>Every folder with the prefix of its games' ids. C:\Games comes first.</summary>
    public IReadOnlyList<(string Prefix, string Path)> All { get; }

    public string Games => All[0].Path;

    /// <param name="ownFolder">Where CTime runs from: the folder it is in is never a game, whatever its name.</param>
    public GameRoots(string games, string? programFiles = null, string? programFilesX86 = null, string? ownFolder = null)
    {
        var all = new List<(string, string)> { ("", games) };
        if (!string.IsNullOrEmpty(programFiles))
            all.Add((ProgramFilesPrefix, programFiles));
        if (!string.IsNullOrEmpty(programFilesX86) && programFilesX86 != programFiles) // the same on 32-bit Windows
            all.Add((ProgramFilesX86Prefix, programFilesX86));
        All = all;
        _ownFolder = ownFolder;
    }

    /// <summary>Is this the id of a game: a safe folder name, and in Program Files not one of Windows' or CTime's folders.</summary>
    public static bool IsGameId(string? id)
    {
        if (id is null)
            return false;

        var (prefix, name) = Split(id);
        return GameFolder.IsGameName(name) && (prefix == "" || !IsSystemFolder(name));
    }

    /// <summary>The id for people: "Half-Life (Program Files (x86))".</summary>
    public static string Label(string id) => Split(id) switch
    {
        (ProgramFilesPrefix, var name) => $"{name} (Program Files)",
        (ProgramFilesX86Prefix, var name) => $"{name} (Program Files (x86))",
        _ => id,
    };

    /// <summary>The folder a game is in (one of <see cref="All"/>) and the game's own folder name there.</summary>
    public (string Root, string Name) Find(string id)
    {
        var (prefix, name) = Split(id);
        var root = All.FirstOrDefault(root => root.Prefix == prefix).Path;
        if (root is null || !IsGameId(id) || IsOwnFolder(root, name))
            throw new ArgumentException($"Not a game: {id}");

        return (root, name);
    }

    public string PathOf(string id)
    {
        var (root, name) = Find(id);
        return GameFolder.PathIn(root, name);
    }

    /// <summary>The games on this PC. <paramref name="shortcutsOf"/> gives the desktop shortcuts of a game.</summary>
    public List<GameInfo> List(Func<string, List<string>> shortcutsOf) => All
        .SelectMany(root => GameFolder.List(root.Path, root.Prefix,
            name => IsGameId(root.Prefix + name) && !IsOwnFolder(root.Path, name), shortcutsOf))
        .ToList();

    private static (string Prefix, string Name) Split(string id)
    {
        foreach (var prefix in new[] { ProgramFilesPrefix, ProgramFilesX86Prefix })
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal))
                return (prefix, id[prefix.Length..]);
        }

        return ("", id);
    }

    // "Microsoft Games" stays: Age of Empires and other old network games install there.
    private static bool IsSystemFolder(string name) =>
        NotGames.Contains(name)
        || name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase)
        || (name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) && !name.Equals("Microsoft Games", StringComparison.OrdinalIgnoreCase));

    private bool IsOwnFolder(string root, string name) =>
        _ownFolder is not null
        && Path.GetRelativePath(root, _ownFolder).Split(Path.DirectorySeparatorChar)[0].Equals(name, StringComparison.OrdinalIgnoreCase);
}
