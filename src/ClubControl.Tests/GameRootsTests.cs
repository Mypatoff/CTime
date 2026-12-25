using ClubControl.Shared.Games;
using Xunit;

namespace ClubControl.Tests;

/// <summary>Games in Program Files: listed, copied to the same place, and Windows' own folders left alone.</summary>
public sealed class GameRootsTests : IDisposable
{
    private readonly TestPc _source = new();
    private readonly TestPc _target = new();

    public void Dispose()
    {
        _source.Dispose();
        _target.Dispose();
    }

    private static void Put(string root, string game, byte content)
    {
        Directory.CreateDirectory(Path.Combine(root, game));
        File.WriteAllBytes(Path.Combine(root, game, "game.exe"), [content]);
    }

    [Fact]
    public void All_three_folders_are_listed_with_their_own_ids()
    {
        Put(_source.GamesRoot, "CS", 1);
        Put(_source.ProgramFiles, "CS", 2);
        Put(_source.ProgramFilesX86, "Microsoft Games", 3);
        foreach (var system in new[] { "ClubControl", "Common Files", "Windows Defender", "Microsoft Office" })
            Put(_source.ProgramFiles, system, 4);

        Assert.Equal(["CS", "ProgramFiles:CS", "ProgramFilesX86:Microsoft Games"], _source.Worker.ListGames().Select(g => g.Name));
    }

    [Theory]
    [InlineData("ProgramFiles:Half-Life", true)]
    [InlineData("ProgramFilesX86:Half-Life", true)]
    [InlineData("ProgramFiles:ClubControl", false)]
    [InlineData("ProgramFiles:windows nt", false)]
    [InlineData("ProgramFiles:..", false)]
    [InlineData("ProgramFiles:a\\b", false)]
    [InlineData("ProgramFiles:.ctime-incoming", false)]
    [InlineData("Windows:System32", false)]
    public void Only_safe_game_ids_are_accepted(string id, bool accepted) => Assert.Equal(accepted, GameRoots.IsGameId(id));

    [Fact]
    public void The_folder_ctime_runs_from_is_never_a_game()
    {
        var folder = Path.Combine(_source.ProgramFiles, "My Club");
        var roots = new GameRoots(_source.GamesRoot, _source.ProgramFiles, ownFolder: Path.Combine(folder, "Client"));
        Put(_source.ProgramFiles, "My Club", 1);

        Assert.Empty(roots.List(_ => new()));
        Assert.Throws<ArgumentException>(() => roots.Find("ProgramFiles:My Club"));
    }

    [Fact]
    public async Task A_game_in_program_files_arrives_in_program_files()
    {
        const string game = "ProgramFilesX86:Half-Life";
        Put(_source.ProgramFilesX86, "Half-Life", 7);

        var prepared = await _source.PrepareAsync(game);
        _source.SendTo(_target, game, prepared.ManifestSha256);
        var done = await _target.FinishAsync();

        Assert.Equal(GameWorkState.Done, done.State);
        Assert.Equal([7], File.ReadAllBytes(Path.Combine(_target.ProgramFilesX86, "Half-Life", "game.exe")));
        Assert.False(Directory.Exists(Path.Combine(_target.GamesRoot, "Half-Life")));
        Assert.False(Directory.Exists(Path.Combine(_target.ProgramFilesX86, GameFolder.IncomingName)));
    }
}
