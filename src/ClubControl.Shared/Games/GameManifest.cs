using System.Security.Cryptography;
using System.Text.Json;

namespace ClubControl.Shared.Games;

/// <param name="Path">Inside the game's folder, with "/".</param>
/// <param name="Sha256">Checksum of the contents, so a damaged or swapped file is noticed on the PC that receives it.</param>
public sealed record GameFile(string Path, long Size, DateTime ModifiedUtc, string Sha256);

/// <summary>A desktop shortcut (.lnk) that starts something in the game's folder.</summary>
public sealed record GameShortcut(string Name, byte[] Data);

/// <summary>
/// The full contents list of one game: what the receiving PC must have in the end. The server signs the checksum of this list
/// for every PC, and the list has the checksum of every file, so it does not matter which PC the files come from.
/// </summary>
public sealed class GameManifest
{
    public string Game { get; set; } = "";
    public List<GameFile> Files { get; set; } = new();

    /// <summary>Folders without a file: some games do not start when one is missing.</summary>
    public List<string> EmptyFolders { get; set; } = new();
    public List<GameShortcut> Shortcuts { get; set; } = new();

    public long TotalBytes() => Files.Sum(file => file.Size);

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this);

    public static string Sha256Of(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>Reads a list that came over the network. Throws <see cref="InvalidDataException"/> when anything in it is not as it should be.</summary>
    public static GameManifest Parse(byte[] data)
    {
        GameManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<GameManifest>(data);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The list of files is damaged.", ex);
        }

        if (manifest is null || !GameRoots.IsGameId(manifest.Game))
            throw new InvalidDataException("The list of files has no game name.");

        // Windows does not tell "Map" and "map" apart, so two such files would overwrite each other.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (!GameFolder.IsSafePath(file.Path) || file.Size < 0 || file.Sha256 is not { Length: 64 } || !seen.Add(file.Path))
                throw new InvalidDataException($"The list of files has a wrong entry: {file.Path}");
        }

        if (manifest.EmptyFolders.FirstOrDefault(folder => !GameFolder.IsSafePath(folder)) is { } wrongFolder)
            throw new InvalidDataException($"The list of files has a wrong folder: {wrongFolder}");
        if (manifest.Shortcuts.FirstOrDefault(s => !GameFolder.IsSafeName(s.Name) || !s.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) is { } wrong)
            throw new InvalidDataException($"The list of files has a wrong shortcut: {wrong.Name}");

        return manifest;
    }
}

/// <summary>Makes the <see cref="GameManifest"/> of a game: reads every file once to compute its checksum.</summary>
public sealed class GameManifestBuilder
{
    // Checksums from earlier, so that starting again after a pause does not read 50 GB once more.
    private readonly Dictionary<string, (long Size, DateTime ModifiedUtc, string Sha256)> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="progress">Called with the bytes read so far and the bytes in total.</param>
    public GameManifest Build(GameRoots roots, string game, List<GameShortcut> shortcuts, Action<long, long> progress, CancellationToken stop)
    {
        var (root, name) = roots.Find(game);
        var folder = new DirectoryInfo(GameFolder.PathIn(root, name));
        if (!folder.Exists)
            throw new DirectoryNotFoundException($"{folder.FullName} does not exist.");
        GameFolder.RefuseLinks(root, folder.FullName);
        GameFolder.RefuseLinksIn(folder);

        var files = folder.EnumerateFiles("*", GameFolder.AllBelow).ToList();
        var total = files.Sum(file => file.Length);
        long done = 0;

        var manifest = new GameManifest { Game = game, Shortcuts = shortcuts };
        foreach (var file in files)
        {
            var path = RelativePath(folder, file.FullName);
            if (!GameFolder.IsSafePath(path))
                throw new InvalidDataException($"Windows cannot copy a file with this name: {path}");

            var before = done;
            var sha256 = Checksum(file, read => progress(before + read, total), stop);
            done += file.Length;
            manifest.Files.Add(new GameFile(path, file.Length, file.LastWriteTimeUtc, sha256));
        }

        manifest.EmptyFolders = folder.EnumerateDirectories("*", GameFolder.AllBelow)
            .Where(sub => !sub.EnumerateFileSystemInfos().Any())
            .Select(sub => RelativePath(folder, sub.FullName))
            .Where(GameFolder.IsSafePath)
            .ToList();
        return manifest;
    }

    private static string RelativePath(DirectoryInfo folder, string fullPath) =>
        Path.GetRelativePath(folder.FullName, fullPath).Replace(Path.DirectorySeparatorChar, '/');

    private string Checksum(FileInfo file, Action<long> read, CancellationToken stop)
    {
        if (_known.TryGetValue(file.FullName, out var known) && known.Size == file.Length && known.ModifiedUtc == file.LastWriteTimeUtc)
            return known.Sha256;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        var buffer = new byte[1024 * 1024];
        long total = 0;
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            stop.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
            read(total += count);
        }

        var sha256 = Convert.ToHexString(hash.GetHashAndReset());
        _known[file.FullName] = (file.Length, file.LastWriteTimeUtc, sha256);
        return sha256;
    }
}
