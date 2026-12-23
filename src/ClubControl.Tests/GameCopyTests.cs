using System.Security.Cryptography;
using System.Text.Json;
using ClubControl.Shared.Games;

namespace ClubControl.Tests;

/// <summary>Copies real files over real connections between two or three "PCs" on this computer.</summary>
public class GameCopyTests : IDisposable
{
    private const string Game = "Counter-Strike 1.6";
    private readonly TestPc _source = new();
    private readonly TestPc _target = new();
    private readonly TestPc _third = new();

    public void Dispose()
    {
        _source.Dispose();
        _target.Dispose();
        _third.Dispose();
    }

    private static byte[] Random(int size) => RandomNumberGenerator.GetBytes(size);

    private void MakeGame()
    {
        _source.Write(Game, "hl.exe", Random(300_000));
        _source.Write(Game, "cstrike/maps/de_dust2.bsp", Random(5_000_000));
        _source.Write(Game, "cstrike/sound/Привет мир.wav", Random(70_000));
        _source.Write(Game, "cstrike/empty.txt", []);
        for (var i = 0; i < 300; i++)
            _source.Write(Game, $"cstrike/models/{i}.mdl", Random(i * 7));
        Directory.CreateDirectory(_source.PathOf(Game, "cstrike/save"));
        _source.Shortcuts[Game] = [new GameShortcut("CS 1.6.lnk", [1, 2, 3])];
    }

    private static Dictionary<string, string> Contents(TestPc pc, string game) =>
        Directory.EnumerateFiles(Path.Combine(pc.GamesRoot, game), "*", SearchOption.AllDirectories).ToDictionary(
            file => Path.GetRelativePath(pc.GamesRoot, file),
            file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) + File.GetLastWriteTimeUtc(file).ToString("O"));

    private void AssertSame(TestPc pc)
    {
        Assert.Equal(Contents(_source, Game), Contents(pc, Game));
        Assert.True(Directory.Exists(pc.PathOf(Game, "cstrike/save")));
        Assert.False(Directory.Exists(Path.Combine(pc.GamesRoot, GameFolder.IncomingName)));
    }

    [Fact]
    public async Task A_game_arrives_complete_with_its_shortcut_and_can_be_sent_on()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        Assert.Equal((GameWorkState.Done, prepared.TotalBytes), (prepared.State, prepared.DoneBytes));
        Assert.True(prepared.Scan!.Checked);

        _source.SendTo(_target, Game, prepared.ManifestSha256);
        var received = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Done, ""), (received.State, received.Detail));
        Assert.Equal(prepared.TotalBytes, received.DoneBytes);
        Assert.Equal(prepared.TotalBytes, received.TotalBytes);
        AssertSame(_target);
        Assert.Equal([$"{Game}: CS 1.6.lnk"], _target.Placed);
        Assert.Equal(1, _source.FirewallOpened);

        // The PC that just got it helps with the next one.
        _target.SendTo(_third, Game, prepared.ManifestSha256);
        Assert.Equal(GameWorkState.Done, (await _third.FinishAsync()).State);
        AssertSame(_third);
    }

    [Fact]
    public async Task Only_missing_and_different_files_are_copied_and_nothing_is_deleted()
    {
        MakeGame();
        var first = await _source.PrepareAsync(Game);
        _source.SendTo(_target, Game, first.ManifestSha256);
        await _target.FinishAsync();

        _target.Write(Game, "cstrike/save/my-game.sav", [9]);
        File.SetAttributes(_target.PathOf(Game, "hl.exe"), FileAttributes.ReadOnly);
        _source.Write(Game, "hl.exe", Random(300_001));
        var second = await _source.PrepareAsync(Game);
        Assert.NotEqual(first.ManifestSha256, second.ManifestSha256);

        // Without the space for more than that one file it still works.
        _target.Free = GameReceiver.KeepFreeBytes + 300_001;
        _source.SendTo(_target, Game, second.ManifestSha256);
        var status = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Done, ""), (status.State, status.Detail));
        Assert.Equal(File.ReadAllBytes(_source.PathOf(Game, "hl.exe")), File.ReadAllBytes(_target.PathOf(Game, "hl.exe")));
        Assert.True(File.Exists(_target.PathOf(Game, "cstrike/save/my-game.sav")));
    }

    [Fact]
    public async Task When_the_PC_is_needed_it_stops_at_once_keeps_the_old_game_and_goes_on_later()
    {
        MakeGame();
        _source.Write(Game, "big.pak", Random(200_000_000));
        _target.Write(Game, "hl.exe", [1, 2, 3]);
        var prepared = await _source.PrepareAsync(Game);
        _source.SendTo(_target, Game, prepared.ManifestSha256);

        await _target.CopiedAsync(20_000_000);
        _target.Worker.SetAllowed(false); // a player's session starts

        var paused = await _target.FinishAsync();
        Assert.Equal(GameWorkState.Paused, paused.State);
        Assert.False(_target.Worker.IsBusy);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(_target.PathOf(Game, "hl.exe")));
        Assert.Empty(_target.Placed);
        Assert.Equal(GameWorkAnswer.NotNow, _target.Start(new GameWorkOrder { Id = "x", Kind = GameWorkKind.Prepare, Game = Game }));

        _target.RestartClient();
        _source.SendTo(_target, Game, prepared.ManifestSha256);
        Assert.Equal(GameWorkState.Done, (await _target.FinishAsync()).State);
        AssertSame(_target);
    }

    [Fact]
    public async Task When_the_sending_PC_is_needed_the_other_one_notices_and_can_go_on_from_a_third()
    {
        MakeGame();
        _source.Write(Game, "big.pak", Random(200_000_000));
        var prepared = await _source.PrepareAsync(Game);
        _source.SendTo(_third, Game, prepared.ManifestSha256);
        Assert.Equal(GameWorkState.Done, (await _third.FinishAsync()).State);

        _source.SendTo(_target, Game, prepared.ManifestSha256);
        await _target.CopiedAsync(20_000_000);
        _source.Worker.SetAllowed(false);

        var lost = await _target.FinishAsync();
        Assert.Equal((GameWorkState.Failed, GameWorkProblem.ConnectionLost), (lost.State, lost.Problem));
        Assert.False(_source.Worker.IsBusy);

        _third.SendTo(_target, Game, prepared.ManifestSha256);
        Assert.Equal(GameWorkState.Done, (await _target.FinishAsync()).State);
        AssertSame(_target);
    }

    [Fact]
    public async Task Damage_left_by_a_power_cut_is_noticed_and_copied_again()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        var incoming = Path.Combine(_target.GamesRoot, GameFolder.IncomingName, Game);
        Directory.CreateDirectory(Path.Combine(incoming, "cstrike", "maps"));
        File.WriteAllBytes(Path.Combine(incoming, "hl.exe"), new byte[300_000]);                          // full length, only zeros
        File.WriteAllBytes(Path.Combine(incoming, "cstrike", "maps", "de_dust2.bsp"), new byte[1_000_000]); // a piece, wrong
        File.WriteAllBytes(Path.Combine(incoming, "left-over.tmp"), new byte[10]);                         // not part of the game

        _source.SendTo(_target, Game, prepared.ManifestSha256);
        var status = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Done, ""), (status.State, status.Detail));
        Assert.Equal(status.TotalBytes, status.DoneBytes);
        AssertSame(_target);
    }

    [Fact]
    public async Task A_game_that_changes_while_it_is_sent_is_not_installed()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        _source.Write(Game, "hl.exe", Random(300_000)); // same size, other contents: a virus, or an update of the game

        _source.SendTo(_target, Game, prepared.ManifestSha256);
        var status = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Failed, GameWorkProblem.FilesChanged), (status.State, status.Problem));
        Assert.False(File.Exists(_target.PathOf(Game, "hl.exe")));
        Assert.Empty(_target.Placed);
    }

    [Fact]
    public async Task Without_enough_space_nothing_is_copied()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        _target.Free = GameReceiver.KeepFreeBytes + 1_000_000;

        _source.SendTo(_target, Game, prepared.ManifestSha256);
        var status = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Failed, GameWorkProblem.NotEnoughSpace, "1 GB"), (status.State, status.Problem, status.Detail));
        Assert.False(Directory.Exists(Path.Combine(_target.GamesRoot, Game)));
    }

    [Fact]
    public async Task Another_PC_than_the_named_one_gets_nothing()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        _source.Offer(new GameOffer { Id = "a", Game = Game, ManifestSha256 = prepared.ManifestSha256, ReceiverAddress = _target.Address.ToString() });

        _third.Start(new GameWorkOrder { Id = "a", Kind = GameWorkKind.Receive, Game = Game, ManifestSha256 = prepared.ManifestSha256, SenderAddress = _source.Address.ToString() });
        var status = await _third.FinishAsync();

        Assert.Equal((GameWorkState.Failed, GameWorkProblem.ConnectionLost), (status.State, status.Problem));
        Assert.False(Directory.Exists(Path.Combine(_third.GamesRoot, Game)));
        Assert.Contains(_source.Lines, line => line.Contains("meant for"));
    }

    [Fact]
    public async Task Nobody_can_connect_when_nothing_is_being_sent()
    {
        _target.Start(new GameWorkOrder { Id = "a", Kind = GameWorkKind.Receive, Game = Game, ManifestSha256 = "00", SenderAddress = _source.Address.ToString() });
        Assert.Equal(GameWorkProblem.CannotConnect, (await _target.FinishAsync()).Problem);
    }

    [Fact]
    public async Task Orders_without_the_right_signature_are_refused()
    {
        MakeGame();
        var order = JsonSerializer.Serialize(new GameWorkOrder { Id = "a", Kind = GameWorkKind.Prepare, Game = Game });

        Assert.Equal(GameWorkAnswer.Refused, _source.Worker.Start(order, null));
        Assert.Equal(GameWorkAnswer.Refused, _source.Worker.Start(order, GameWorkSigning.SignOrder(_target.TokenHash, order)));       // another PC's
        Assert.Equal(GameWorkAnswer.Refused, _source.Worker.Start(order + " ", GameWorkSigning.SignOrder(_source.TokenHash, order))); // changed
        Assert.Equal(GameWorkAnswer.Refused, _source.Worker.Offer(order, GameWorkSigning.SignOrder(_source.TokenHash, order)));       // for something else
        _source.Token = null;
        Assert.Equal(GameWorkAnswer.Refused, _source.Worker.Start(order, "x"));

        await Task.Delay(50);
        Assert.Equal(GameWorkState.None, _source.Worker.Status().State);
    }

    [Fact]
    public async Task A_PC_whose_client_restarted_says_that_it_has_no_game_ready()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        _source.RestartClient();

        Assert.Equal(GameWorkState.None, _source.Worker.Status().State);
        Assert.Equal(GameWorkAnswer.NotReady, _source.Offer(new GameOffer
        {
            Id = "a", Game = Game, ManifestSha256 = prepared.ManifestSha256, ReceiverAddress = _target.Address.ToString(),
        }));
    }

    [Fact]
    public void The_list_of_games_has_sizes_and_shortcuts_and_leaves_out_what_is_not_a_game()
    {
        MakeGame();
        Directory.CreateDirectory(Path.Combine(_source.GamesRoot, "empty"));
        _source.Write(GameFolder.IncomingName, "half/file", [1]);
        _source.Write("Dota", "dota.exe", new byte[10]);
        File.WriteAllText(Path.Combine(_source.GamesRoot, "readme.txt"), "x");

        var games = _source.Worker.ListGames();

        Assert.Equal([Game, "Dota"], games.Select(g => g.Name));
        Assert.Equal(["CS 1.6"], games[0].Shortcuts);
        Assert.Equal((304, 5_370_000L + Enumerable.Range(0, 300).Sum(i => i * 7)), (games[0].FileCount, games[0].Bytes));
    }

    [Fact]
    public void Old_leftovers_are_thrown_away_new_ones_stay()
    {
        _target.Write(GameFolder.IncomingName, "Old/file", [1]); // written in 2020
        var old = Path.Combine(_target.GamesRoot, GameFolder.IncomingName, "Old");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-4));
        var fresh = Path.Combine(_target.GamesRoot, GameFolder.IncomingName, "New");
        Directory.CreateDirectory(fresh);

        GameReceiver.CleanUp(_target.GamesRoot, DateTime.UtcNow);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(fresh));

        GameReceiver.CleanUp(_target.GamesRoot, DateTime.UtcNow.AddDays(4));
        Assert.False(Directory.Exists(Path.Combine(_target.GamesRoot, GameFolder.IncomingName)));
        GameReceiver.CleanUp(Path.Combine(_target.Folder, "no games folder"), DateTime.UtcNow);
    }

    /// <summary>False where Windows does not let this account make links (then there is nothing to test).</summary>
    private static bool TryLink(string link, string target)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Fact]
    public void The_clean_up_never_follows_a_link_out_of_the_games_folder()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(_target.Folder, "Program Files", "Something")).FullName;
        File.WriteAllText(Path.Combine(elsewhere, "important.txt"), "x");
        if (!TryLink(Path.Combine(_target.GamesRoot, GameFolder.IncomingName), Path.Combine(_target.Folder, "Program Files")))
            return;

        Assert.Throws<IOException>(() => GameReceiver.CleanUp(_target.GamesRoot, DateTime.UtcNow.AddDays(30)));

        Assert.True(File.Exists(Path.Combine(elsewhere, "important.txt")));
    }

    [Theory]
    [InlineData("game")]
    [InlineData("incoming")]
    public async Task A_link_in_the_games_folder_does_not_lead_the_copy_somewhere_else(string where)
    {
        MakeGame();
        var elsewhere = Directory.CreateDirectory(Path.Combine(_target.Folder, "elsewhere")).FullName;
        if (!TryLink(where == "game" ? _target.PathOf(Game, "cstrike") : Path.Combine(_target.GamesRoot, GameFolder.IncomingName, Game, "cstrike"), elsewhere))
            return;

        var prepared = await _source.PrepareAsync(Game);
        _source.SendTo(_target, Game, prepared.ManifestSha256);
        var status = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Failed, GameWorkProblem.CannotWrite), (status.State, status.Problem));
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    [Fact]
    public async Task A_game_with_a_link_in_it_is_not_sent_without_the_linked_part()
    {
        MakeGame();
        var elsewhere = Directory.CreateDirectory(Path.Combine(_source.Folder, "disk D")).FullName;
        if (!TryLink(_source.PathOf(Game, "cstrike/maps2"), elsewhere))
            return;

        var status = await _source.PrepareAsync(Game);
        Assert.Equal((GameWorkState.Failed, GameWorkProblem.CannotRead), (status.State, status.Problem));
        Assert.Contains("maps2", status.Detail);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_happens_after_the_last_byte_does_not_leave_half_a_game(bool virusScannerTakesAFile)
    {
        MakeGame();
        _target.Write(Game, "hl.exe", [1, 2, 3]);
        var before = Contents(_target, Game);
        var prepared = await _source.PrepareAsync(Game);
        _target.Flushing = virusScannerTakesAFile
            ? () => File.Delete(Path.Combine(_target.GamesRoot, GameFolder.IncomingName, Game, "cstrike", "models", "299.mdl"))
            : () => _target.Worker.SetAllowed(false); // a player's session starts
        _source.SendTo(_target, Game, prepared.ManifestSha256);

        var status = await _target.FinishAsync();
        Assert.Equal(virusScannerTakesAFile ? (GameWorkState.Failed, GameWorkProblem.CannotWrite) : (GameWorkState.Paused, GameWorkProblem.None), (status.State, status.Problem));
        Assert.Equal(before, Contents(_target, Game));

        _target.Flushing = null;
        _target.Worker.SetAllowed(true);
        _source.SendTo(_target, Game, prepared.ManifestSha256);
        Assert.Equal(GameWorkState.Done, (await _target.FinishAsync()).State);
        AssertSame(_target);
    }

    [Fact]
    public async Task A_file_in_use_leaves_the_old_game_as_it_was()
    {
        MakeGame();
        var first = await _source.PrepareAsync(Game);
        _source.SendTo(_target, Game, first.ManifestSha256);
        await _target.FinishAsync();
        var before = Contents(_target, Game);

        _source.Write(Game, "hl.exe", Random(300_001));
        _source.Write(Game, "cstrike/models/299.mdl", Random(50));
        var second = await _source.PrepareAsync(Game);
        using (File.Open(_target.PathOf(Game, "cstrike/models/299.mdl"), FileMode.Open, FileAccess.Read, FileShare.Read)) // the game is still running
        {
            _source.SendTo(_target, Game, second.ManifestSha256);
            var status = await _target.FinishAsync();
            Assert.Equal((GameWorkState.Failed, GameWorkProblem.CannotWrite, "cstrike/models/299.mdl"), (status.State, status.Problem, status.Detail));
            Assert.Equal(before, Contents(_target, Game));
        }

        _source.SendTo(_target, Game, second.ManifestSha256);
        Assert.Equal(GameWorkState.Done, (await _target.FinishAsync()).State);
        AssertSame(_target);
        Assert.Equal(3, _target.Flushed);
    }

    [Fact]
    public async Task A_download_that_goes_silent_ends_with_an_error()
    {
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        var answer = Task.Run(async () =>
        {
            var client = await server.AcceptTcpClientAsync();
            await client.GetStream().ReadAsync(new byte[4096]);
            await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\nonly the beginning"u8.ToArray());
            return client; // and then nothing more, without closing
        });

        using var http = new HttpClient();
        await Assert.ThrowsAsync<TimeoutException>(() => FileDownload.ToFileAsync(http, $"http://{server.LocalEndpoint}/x", Path.Combine(_target.Folder, "x"),
            TimeSpan.FromMilliseconds(300), CancellationToken.None));

        (await answer).Dispose();
        server.Stop();
    }

    [Fact]
    public async Task When_the_port_is_taken_the_PC_says_that_it_cannot_send()
    {
        MakeGame();
        var prepared = await _source.PrepareAsync(Game);
        var other = new System.Net.Sockets.TcpListener(_source.Address, TestPc.Port);
        other.Start();
        try
        {
            Assert.Equal(GameWorkAnswer.CannotSend, _source.Offer(new GameOffer
            {
                Id = "a", Game = Game, ManifestSha256 = prepared.ManifestSha256, ReceiverAddress = _target.Address.ToString(),
            }));
            Assert.False(_source.Worker.IsBusy);
        }
        finally
        {
            other.Stop();
        }
    }

    // ---- names from another PC ----

    [Theory]
    [InlineData("maps/de_dust2.bsp", true)]
    [InlineData("a b/Ўзбекча.txt", true)]
    [InlineData("com/config.cfg", true)]
    [InlineData("../evil.exe", false)]
    [InlineData("maps/../../evil.exe", false)]
    [InlineData("/evil.exe", false)]
    [InlineData("C:/Windows/evil.exe", false)]
    [InlineData("a\\..\\b", false)]
    [InlineData("file.txt:stream", false)]
    [InlineData("a//b", false)]
    [InlineData("NUL", false)]
    [InlineData("com1.txt", false)]
    [InlineData("dot.", false)]
    [InlineData("space ", false)]
    [InlineData("", false)]
    public void Paths_never_lead_out_of_the_games_folder(string path, bool safe) => Assert.Equal(safe, GameFolder.IsSafePath(path));

    [Fact]
    public void A_list_with_a_wrong_entry_is_refused_as_a_whole()
    {
        static byte[] With(Action<GameManifest> change)
        {
            var manifest = new GameManifest { Game = "Dota", Files = [new GameFile("a.txt", 1, DateTime.UnixEpoch, new string('0', 64))] };
            change(manifest);
            return manifest.ToBytes();
        }

        Assert.Equal("Dota", GameManifest.Parse(With(_ => { })).Game);
        Action<GameManifest>[] wrong =
        [
            m => m.Game = "..",
            m => m.Game = GameFolder.IncomingName,
            m => m.Files.Add(new GameFile("../a.txt", 1, DateTime.UnixEpoch, new string('0', 64))),
            m => m.Files.Add(new GameFile("A.TXT", 1, DateTime.UnixEpoch, new string('0', 64))),
            m => m.Files.Add(new GameFile("b.txt", -1, DateTime.UnixEpoch, new string('0', 64))),
            m => m.EmptyFolders.Add("../x"),
            m => m.Shortcuts.Add(new GameShortcut("evil.exe", [])),
            m => m.Shortcuts.Add(new GameShortcut("../x.lnk", [])),
        ];
        foreach (var change in wrong)
            Assert.Throws<InvalidDataException>(() => GameManifest.Parse(With(change)));
        Assert.Throws<InvalidDataException>(() => GameManifest.Parse("nonsense"u8.ToArray()));
    }

    // ---- helpers (Visual C++, DirectX) ----

    [Fact]
    public async Task Only_missing_helpers_are_installed_and_a_failed_one_does_not_stop_the_others()
    {
        _target.Missing = GameHelpers.All.Where(h => h.Id is "vc2005x86" or "vc2010x86" or "directx").ToList();
        _target.FailsToInstall.Add("vc2010x86");

        _target.Start(new GameWorkOrder { Id = "a", Kind = GameWorkKind.InstallHelpers, Helpers = GameHelpers.All.Select(h => new GameHelperFile(h.Id, h.FileName, h.Sha256)).ToList() });
        var status = await _target.FinishAsync();

        Assert.Equal((GameWorkState.Failed, GameWorkProblem.InstallFailed, "Visual C++ 2010 (x86)"), (status.State, status.Problem, status.Detail));
        Assert.Equal(["Visual C++ 2005 (x86)", "DirectX (June 2010)"], status.InstalledHelpers);
        Assert.True(status.NeedsRestart);
    }

    [Fact]
    public async Task Without_administrator_rights_it_says_so_unless_nothing_is_missing()
    {
        _target.IsAdministrator = false;
        var order = new GameWorkOrder { Id = "a", Kind = GameWorkKind.InstallHelpers, Helpers = GameHelpers.All.Select(h => new GameHelperFile(h.Id, h.FileName, h.Sha256)).ToList() };

        _target.Start(order);
        Assert.Equal(GameWorkState.Done, (await _target.FinishAsync()).State);

        _target.Missing = GameHelpers.All.Take(1).ToList();
        _target.Start(order);
        Assert.Equal(GameWorkProblem.NeedsAdministrator, (await _target.FinishAsync()).Problem);
    }

    [Fact]
    public void Missing_helpers_are_found_by_files_and_installed_programs()
    {
        Assert.Equal(13, GameHelpers.All.Count);
        Assert.Equal(13, GameHelpers.All.Select(h => h.FileName).Distinct().Count());
        Assert.All(GameHelpers.All, h => Assert.Equal(64, h.Sha256.Length));

        Assert.Equal(13, GameHelpers.Missing((_, _) => false, []).Count);

        string[] programs =
        [
            "Microsoft Visual C++ 2005 Redistributable", "Microsoft Visual C++ 2008 Redistributable - x64 9.0.30729.6161", "Steam",
        ];
        var missing = GameHelpers.Missing((is64Bit, file) => is64Bit || file.StartsWith("msvc"), programs).Select(h => h.Id).ToList();
        Assert.Equal(["vc2008x86", "vc2022x86", "vc2005x64", "directx"], missing);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(3010, true, true)]
    [InlineData(1638, true, false)]
    [InlineData(1603, false, false)]
    [InlineData(1602, false, false)]
    public void Exit_codes_of_installers(int code, bool installed, bool restart) => Assert.Equal((installed, restart), GameHelpers.ReadExitCode(code));
}
