using System.Text.Json;
using ClubControl.Server.Data;
using ClubControl.Server.Data.Models;
using ClubControl.Server.Services;
using ClubControl.Server.Services.Games;
using ClubControl.Shared;
using ClubControl.Shared.Games;
using ClubControl.Tests;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Tests;

/// <summary>
/// A whole club in one test: the real job service and database, and PCs that really copy files from each other on this computer.
/// Only the SignalR connection between them is replaced.
/// </summary>
public sealed class GameJobServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ctime-job-").FullName;
    private readonly ServiceProvider _services;
    private readonly FakeLink _link = new();
    private readonly FakeHelperFiles _helperFiles = new();
    private readonly GameJobService _jobs;
    private readonly List<TestPc> _pcs = new();

    public GameJobServiceTests()
    {
        _services = new ServiceCollection()
            .AddDbContext<ClubDbContext>(options => options.UseSqlite($"Data Source={Path.Combine(_folder, "test.db")};Pooling=False"))
            .BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ClubDbContext>().Database.EnsureCreated();
        _jobs = new GameJobService(_services.GetRequiredService<IServiceScopeFactory>(), _link, _helperFiles) {
            Interval = TimeSpan.FromMilliseconds(20), NotNowPause = TimeSpan.FromMilliseconds(400),
        };
    }

    public void Dispose()
    {
        _jobs.Stop();
        SpinWait.SpinUntil(() => _jobs.View is not { IsRunning: true }, TimeSpan.FromSeconds(30)); // Windows deletes no file that is still open
        _pcs.ForEach(pc => pc.Dispose());
        _services.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>PCs with the numbers and ids 1, 2, 3...: connected and locked.</summary>
    private void AddPcs(int count)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        for (var i = 1; i <= count; i++)
        {
            var pc = new TestPc();
            var guid = Guid.NewGuid();
            _pcs.Add(pc);
            _link.Pcs[guid] = pc;
            db.Pcs.Add(new Pc
            {
                Id = i, MachineGuid = guid, Number = i, IsOnline = true, State = PcState.Locked, IpAddress = pc.Address.ToString(), AuthTokenHash = pc.TokenHash,
            });
        }

        db.SaveChanges();
    }

    private async Task ChangeAsync(int id, PcState state, bool online = true)
    {
        using var scope = _services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ClubDbContext>().Pcs.Where(p => p.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.State, state).SetProperty(p => p.IsOnline, online));
        _pcs[id - 1].Worker.SetAllowed(online && state == PcState.Locked);
    }

    private GameInfo MakeGame(string name, int bytes)
    {
        _pcs[0].Write(name, "game.exe", new byte[] { 1, 2, 3 });
        _pcs[0].Write(name, "data/big.pak", System.Security.Cryptography.RandomNumberGenerator.GetBytes(bytes));
        _pcs[0].Shortcuts[name] = [new GameShortcut(name + ".lnk", [1])];
        return new GameInfo(name, bytes + 3, 2, [name]);
    }

    private bool Has(int id, string game) =>
        File.Exists(_pcs[id - 1].PathOf(game, "data/big.pak")) && _pcs[id - 1].Placed.Contains($"{game}: {game}.lnk")
        && File.ReadAllBytes(_pcs[id - 1].PathOf(game, "data/big.pak")).AsSpan().SequenceEqual(File.ReadAllBytes(_pcs[0].PathOf(game, "data/big.pak")));

    private async Task<GameJobView> WaitAsync(Func<GameJobView, bool> until)
    {
        for (var i = 0; i < 1500; i++)
        {
            if (_jobs.View is { } view && until(view))
                return view;
            await Task.Delay(20);
        }

        throw new TimeoutException($"Not reached within 30 s: {JsonSerializer.Serialize(_jobs.View)}");
    }

    private Task<GameJobView> FinishAsync() => WaitAsync(view => !view.IsRunning);

    private static GameJobRow Row(GameJobView view, int id) => view.Rows.Single(r => r.PcId == id);

    private async Task<List<string>> LogAsync()
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ClubDbContext>().EventLogEntries.OrderBy(e => e.Id)
            .Select(e => $"{e.PcId} {e.Type}: {e.Message}").ToListAsync();
    }

    [Fact]
    public async Task Two_games_reach_every_PC_and_the_first_ones_help_to_send_them()
    {
        AddPcs(8);
        var games = new[] { MakeGame("Dota", 3_000_000), MakeGame("CS 1.6", 1_000_000) };

        Assert.Equal(2, (await _jobs.ListGamesAsync(_link.Pcs.First().Key)).Count);
        Assert.True(_jobs.StartSending(1, games, Enumerable.Range(1, 8)));
        Assert.False(_jobs.StartHelpers([2])); // one job at a time
        var view = await FinishAsync();

        Assert.Equal((1.0, false), (view.Percent, view.WasStopped));
        Assert.All(Enumerable.Range(2, 7), id =>
        {
            Assert.True(Has(id, "Dota") && Has(id, "CS 1.6"));
            Assert.Equal((GameRowState.Done, 2), (Row(view, id).State, Row(view, id).Finished.Count));
        });
        Assert.True(_pcs.Count(pc => pc.FirewallOpened > 0) > 1, "only the first PC was sending");
        Assert.All(_pcs, pc => Assert.False(pc.Worker.IsBusy));

        var log = await LogAsync();
        Assert.Equal("1 Games: Sending Dota, CS 1.6 to 7 PC(s)", log[0]);
        Assert.Contains("5 Games: Got Dota, CS 1.6", log);
        Assert.Equal(" Games: Finished on all PCs", log[^1]);
        Assert.Equal(9, log.Count);
    }

    [Fact]
    public async Task PCs_that_are_off_or_in_use_get_it_later()
    {
        AddPcs(4);
        await ChangeAsync(3, PcState.PrepaySession);
        await ChangeAsync(4, PcState.Locked, online: false);
        _jobs.StartSending(1, [MakeGame("Dota", 2_000_000)], [2, 3, 4]);

        var view = await WaitAsync(v => Row(v, 2).State == GameRowState.Done);
        Assert.Equal((GameRowState.PcInUse, GameRowState.PcOff), (Row(view, 3).State, Row(view, 4).State));
        Assert.True(view.IsRunning);
        Assert.False(Has(3, "Dota") || Has(4, "Dota"));

        // Now the PC with the game is in use and the other two are free: PC 2 sends it to them.
        await ChangeAsync(1, PcState.PostpaySession);
        await ChangeAsync(3, PcState.Locked);
        await ChangeAsync(4, PcState.Locked);
        await FinishAsync();
        Assert.True(Has(3, "Dota") && Has(4, "Dota"));
    }

    [Fact]
    public async Task A_player_who_comes_in_the_middle_only_delays_it()
    {
        AddPcs(3);
        _pcs[1].CopyGate.Reset();
        _pcs[2].CopyGate.Reset();
        _jobs.StartSending(1, [MakeGame("Dota", 5_000_000)], [2, 3]);

        await WaitAsync(v => Row(v, 2).State == GameRowState.Copying && _pcs[1].IsAtGate);
        await ChangeAsync(2, PcState.PrepaySession);
        _pcs[1].CopyGate.Set();
        await WaitAsync(v => Row(v, 2).State == GameRowState.PcInUse);
        Assert.False(_pcs[1].Worker.IsBusy);

        await WaitAsync(v => Row(v, 3).State == GameRowState.Copying && _pcs[2].IsAtGate);
        await ChangeAsync(1, PcState.PostpaySession); // now the sending one
        _pcs[2].CopyGate.Set();
        await WaitAsync(v => Row(v, 3).State is GameRowState.Waiting);
        Assert.False(Has(2, "Dota") || Has(3, "Dota"));

        await ChangeAsync(1, PcState.Locked);
        await ChangeAsync(2, PcState.Locked);
        await FinishAsync();
        Assert.True(Has(2, "Dota") && Has(3, "Dota"));
    }

    [Fact]
    public async Task A_client_that_restarts_starts_again_by_itself()
    {
        AddPcs(3);
        _pcs[1].CopyGate.Reset();
        _jobs.StartSending(1, [MakeGame("Dota", 5_000_000)], [2, 3]);
        await WaitAsync(v => Row(v, 2).State == GameRowState.Copying && _pcs[1].IsAtGate);

        _pcs[0].RestartClient(); // has lost the list of the game: it has to be made again
        _pcs[1].RestartClient();

        await FinishAsync();
        Assert.True(Has(2, "Dota") && Has(3, "Dota"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_admin_decides_about_a_virus_warning(bool send)
    {
        AddPcs(2);
        _pcs[0].ScanResult = new VirusScanResult(true, ["HackTool:Win32/Keygen"]);
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2]);

        var view = await WaitAsync(v => v.Items[0].State == GameItemState.NeedsDecision);
        Assert.Equal(["HackTool:Win32/Keygen"], view.Items[0].Scan!.Threats);
        await Task.Delay(200);
        Assert.False(Has(2, "Dota"));

        _jobs.Decide("Dota", send);
        view = await FinishAsync();
        Assert.Equal(send, Has(2, "Dota"));
        Assert.Equal(send ? GameItemState.Ready : GameItemState.LeftOut, view.Items[0].State);
    }

    [Fact]
    public async Task A_game_that_changes_in_the_middle_reaches_all_PCs_in_the_new_version_and_new_threats_are_asked_about()
    {
        AddPcs(3);
        _pcs[0].ScanResult = new VirusScanResult(true, ["HackTool:Win32/Crack"]);
        await ChangeAsync(3, PcState.Locked, online: false);
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2, 3]);
        await WaitAsync(v => v.Items[0].State == GameItemState.NeedsDecision);
        _jobs.Decide("Dota", true);
        await WaitAsync(v => Row(v, 2).State == GameRowState.Done);

        // Somebody changes the game on the first PC, and something bad comes along. The third PC notices that the list is not right any more.
        await ChangeAsync(2, PcState.Locked, online: false);
        MakeGame("Dota", 200_000);
        _pcs[0].ScanResult = new VirusScanResult(true, ["HackTool:Win32/Crack", "Trojan:Win32/Wacatac"]);
        await ChangeAsync(3, PcState.Locked);
        await WaitAsync(v => v.Items[0].State == GameItemState.NeedsDecision);
        Assert.False(Has(3, "Dota"));

        _jobs.Decide("Dota", true);
        await WaitAsync(v => Row(v, 3).State == GameRowState.Done);
        await ChangeAsync(2, PcState.Locked);
        await FinishAsync();
        Assert.True(Has(2, "Dota") && Has(3, "Dota"));
    }

    [Fact]
    public async Task A_full_disk_or_an_old_client_only_affects_that_PC()
    {
        AddPcs(4);
        _pcs[1].Free = 1000;
        _link.OldClients.Add(_pcs[2]);
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2, 3, 4]);

        var view = await FinishAsync();
        Assert.Equal((GameRowState.Failed, GameWorkProblem.NotEnoughSpace), (Row(view, 2).State, Row(view, 2).Problem));
        Assert.Equal((GameRowState.Failed, GameWorkProblem.OldClient), (Row(view, 3).State, Row(view, 3).Problem));
        Assert.True(Has(4, "Dota"));
        Assert.Contains("2 Warning: Dota was not copied: NotEnoughSpace 6 GB", await LogAsync());
    }

    [Fact]
    public async Task A_PC_that_cannot_send_is_not_asked_again_at_once()
    {
        AddPcs(2);
        // Its port is taken by another program, so it can never send.
        using var other = new System.Net.Sockets.TcpListener(_pcs[0].Address, TestPc.Port);
        other.Start();
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2]);

        await WaitAsync(v => v.Items[0].State == GameItemState.Ready);
        await Task.Delay(300);
        var view = _jobs.View!;
        Assert.True(view.IsRunning); // it waits a minute before it tries the same pair again
        Assert.Equal(GameRowState.Waiting, Row(view, 2).State);
        other.Stop();
    }

    [Fact]
    public async Task A_PC_that_says_not_now_does_not_keep_the_others_waiting()
    {
        AddPcs(4);
        _pcs[1].Worker.SetAllowed(false); // the panel sees it as locked, but its password window is open
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2, 3, 4]);

        await WaitAsync(_ => Has(3, "Dota") && Has(4, "Dota"));
        Assert.False(Has(2, "Dota"));

        _pcs[1].Worker.SetAllowed(true);
        Assert.Equal(GameRowState.Done, Row(await FinishAsync(), 2).State);
        Assert.True(Has(2, "Dota"));
    }

    [Fact]
    public async Task When_the_first_PC_has_restarted_the_others_go_on_sending()
    {
        AddPcs(3);
        await ChangeAsync(3, PcState.PostpaySession);
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2, 3]);
        await WaitAsync(v => Row(v, 2).State == GameRowState.Done);

        var scans = _pcs[0].Scans;
        await ChangeAsync(1, PcState.PostpaySession);
        _pcs[0].RestartClient();
        _pcs[0].Worker.SetAllowed(false);
        await ChangeAsync(3, PcState.Locked);

        await FinishAsync();
        Assert.True(Has(3, "Dota"));
        Assert.Equal(scans, _pcs[0].Scans);
    }

    [Fact]
    public async Task When_nobody_else_has_the_game_a_restarted_first_PC_reads_it_again()
    {
        AddPcs(2);
        await ChangeAsync(2, PcState.PostpaySession);
        _jobs.StartSending(1, [MakeGame("Dota", 100_000)], [2]);
        await WaitAsync(v => v.Items[0].State == GameItemState.Ready);
        _pcs[0].RestartClient();
        await ChangeAsync(2, PcState.Locked);

        await FinishAsync();
        Assert.True(Has(2, "Dota"));
        Assert.Equal(2, _pcs[0].Scans);
    }

    [Fact]
    public async Task A_game_that_is_changed_all_the_time_is_given_up_with_the_reason()
    {
        AddPcs(4);
        var game = MakeGame("Dota", 100_000);
        // Every time a copy is about to begin, the game has changed again on the first PC.
        foreach (var pc in _pcs.Skip(1))
            pc.BeforeCopy = () => _pcs[0].Write("Dota", "data/big.pak", System.Security.Cryptography.RandomNumberGenerator.GetBytes(90_000 + Random.Shared.Next(9_000)));
        _jobs.StartSending(1, [game], [2, 3, 4]);

        var view = await FinishAsync();
        Assert.Equal((GameItemState.Failed, GameWorkProblem.FilesChanged), (view.Items[0].State, view.Items[0].Problem));
        Assert.Equal(3, _pcs[0].Scans);
        Assert.All(new[] { 2, 3, 4 }, id => Assert.Equal(GameRowState.Failed, Row(view, id).State));
    }

    [Fact]
    public async Task A_game_that_cannot_be_read_is_not_reported_as_finished()
    {
        AddPcs(2);
        _jobs.StartSending(1, [new GameInfo("Not there", 1, 1, [])], [2]);

        Assert.Equal(GameRowState.Failed, Row(await FinishAsync(), 2).State);
        var log = await LogAsync();
        Assert.Contains(log, line => line.StartsWith("1 Warning: Not there cannot be sent: CannotRead"));
        Assert.DoesNotContain(log, line => line.Contains("Finished"));
    }

    [Fact]
    public async Task Stop_ends_everything_and_a_new_job_can_start()
    {
        AddPcs(3);
        _pcs[1].CopyGate.Reset();
        _pcs[2].CopyGate.Reset();
        var game = MakeGame("Dota", 5_000_000);
        _jobs.StartSending(1, [game], [2, 3]);
        await WaitAsync(v => Row(v, 2).State == GameRowState.Copying && _pcs[1].IsAtGate);

        _jobs.Stop();
        Assert.True((await FinishAsync()).WasStopped);
        _pcs[1].CopyGate.Set();
        _pcs[2].CopyGate.Set();
        for (var i = 0; i < 100 && _pcs.Any(pc => pc.Worker.IsBusy); i++)
            await Task.Delay(20);
        Assert.All(_pcs, pc => Assert.False(pc.Worker.IsBusy));
        Assert.False(Has(2, "Dota") || Has(3, "Dota"));

        Assert.True(_jobs.StartSending(1, [game], [2]));
        await FinishAsync();
        Assert.True(Has(2, "Dota"));
    }

    // ---- helpers ----

    [Fact]
    public async Task Helpers_are_installed_where_they_are_missing()
    {
        AddPcs(7);
        _pcs[1].Missing = GameHelpers.All.ToList();
        _pcs[2].Missing = GameHelpers.All.Take(2).ToList();
        _pcs[2].FailsToInstall.Add(GameHelpers.All[0].Id);
        _pcs[3].Missing = GameHelpers.All.Take(1).ToList();
        _pcs[3].IsAdministrator = false;

        Assert.True(_jobs.StartHelpers(Enumerable.Range(1, 7)));
        var view = await FinishAsync();

        Assert.Equal((GameRowState.Done, 0), (Row(view, 1).State, Row(view, 1).Finished.Count));
        Assert.Equal((GameRowState.Done, 13, true), (Row(view, 2).State, Row(view, 2).Finished.Count, Row(view, 2).NeedsRestart));
        Assert.Equal((GameRowState.Failed, GameWorkProblem.InstallFailed), (Row(view, 3).State, Row(view, 3).Problem));
        Assert.Equal([GameHelpers.All[1].Name], Row(view, 3).Finished);
        Assert.Equal(GameWorkProblem.NeedsAdministrator, Row(view, 4).Problem);

        var log = await LogAsync();
        Assert.Contains("1 Games: Visual C++ and DirectX were already installed", log);
        Assert.Contains("3 Warning: Not everything was installed: InstallFailed Visual C++ 2005 (x86)", log);
    }

    [Fact]
    public async Task What_was_installed_before_a_player_came_is_not_forgotten()
    {
        AddPcs(1);
        _pcs[0].Missing = GameHelpers.All.ToList();
        _pcs[0].Installing = helper =>
        {
            if (helper == GameHelpers.All[4])
                _pcs[0].Worker.SetAllowed(false);
        };
        _jobs.StartHelpers([1]);

        for (var i = 0; i < 250 && _pcs[0].Missing.Count != 8; i++)
            await Task.Delay(20);
        await Task.Delay(200);
        Assert.Equal(8, _pcs[0].Missing.Count); // five done, the rest waits
        await ChangeAsync(1, PcState.Locked);

        Assert.Equal(13, Row(await FinishAsync(), 1).Finished.Count);
    }

    [Fact]
    public async Task Without_internet_the_helpers_job_ends_with_the_reason()
    {
        AddPcs(1);
        _helperFiles.Error = new IOException("no internet");
        _jobs.StartHelpers([1]);

        var view = await FinishAsync();
        Assert.Equal((GameItemState.Failed, GameWorkProblem.CannotDownload, "no internet"), (view.Items[0].State, view.Items[0].Problem, view.Items[0].Detail));
        Assert.Equal(GameRowState.Failed, Row(view, 1).State);
        Assert.Equal([" Warning: Visual C++ and DirectX cannot be installed: CannotDownload no internet", " Games: Ended, nothing could be done"], (await LogAsync())[^2..]);
    }

    private sealed class FakeHelperFiles : IGameHelperFiles
    {
        public Exception? Error { get; set; }

        public async Task<List<GameHelperFile>> GetAsync(Action<double> progress, CancellationToken stop)
        {
            await Task.Delay(50, stop);
            return Error is null ? GameHelpers.All.Select(h => new GameHelperFile(h.Id, h.FileName, h.Sha256)).ToList() : throw Error;
        }
    }

    /// <summary>Hands every question to the simulated PC, as JSON like the real connection does.</summary>
    private sealed class FakeLink : IPcLink
    {
        public Dictionary<Guid, TestPc> Pcs { get; } = new();
        public HashSet<TestPc> OldClients { get; } = new();

        public bool IsConnected(Guid machineGuid) => Pcs.ContainsKey(machineGuid);

        public async Task<T> AskAsync<T>(Guid machineGuid, TimeSpan timeout, string method, params object?[] args)
        {
            var pc = Pcs[machineGuid];
            await Task.Delay(1);
            if (OldClients.Contains(pc))
                throw new HubException("Client didn't provide a result.");

            object answer = method switch
            {
                HubMethodNames.ListGames => pc.Worker.ListGames(),
                HubMethodNames.StartGameWork => pc.Worker.Start((string)args[0]!, (string)args[1]!),
                HubMethodNames.OfferGame => pc.Worker.Offer((string)args[0]!, (string)args[1]!),
                HubMethodNames.GetGameWork => pc.Worker.Status(),
                HubMethodNames.StopGameWork => Stop(pc, (string)args[0]!),
                _ => throw new ArgumentException(method),
            };
            return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(answer))!;
        }

        private static bool Stop(TestPc pc, string id)
        {
            pc.Worker.Stop(id);
            return true;
        }
    }
}
