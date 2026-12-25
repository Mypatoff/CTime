using System.Diagnostics;
using System.Net;
using System.Text.Json;
using ClubControl.Shared.Games;
using ClubControl.Shared.Security;
using Xunit;

namespace ClubControl.Tests;

/// <summary>A gaming PC for the tests: a folder instead of C:\Games and its own address on this computer.</summary>
public sealed class TestPc : IGamePc, IDisposable
{
    public const int Port = 25052;
    private static int _last;

    public string Folder { get; } = Directory.CreateTempSubdirectory("ctime-games-").FullName;
    public string GamesRoot => Path.Combine(Folder, "Games");
    public string ProgramFiles => Path.Combine(Folder, "pf");
    public string ProgramFilesX86 => Path.Combine(Folder, "pf86");
    public GameRoots Roots => new(GamesRoot, ProgramFiles, ProgramFilesX86);
    public string? Token { get; set; } = PcTokenHasher.GenerateToken();
    public string TokenHash => PcTokenHasher.Hash(Token!);

    /// <summary>127.x.x.x is always this computer itself. The process id is part of it, so two test runs at once do not meet.</summary>
    public IPAddress Address { get; } = new([127, (byte)(1 + Environment.ProcessId % 250), (byte)(1 + _last / 250), (byte)(1 + Interlocked.Increment(ref _last) % 250)]);
    public GameWorker Worker { get; private set; }

    public Dictionary<string, List<GameShortcut>> Shortcuts { get; } = new();
    public List<string> Placed { get; } = new();
    public long Free { get; set; } = 1L << 50;
    public VirusScanResult ScanResult { get; set; } = new(true, new List<string>());
    public int FirewallOpened { get; private set; }
    public bool IsAdministrator { get; set; } = true;
    public List<GameHelper> Missing { get; set; } = new();
    public List<string> FailsToInstall { get; } = new();
    public Action<GameHelper>? Installing { get; set; }
    public List<string> Lines { get; } = new();

    public TestPc()
    {
        Directory.CreateDirectory(GamesRoot);
        Worker = new GameWorker(this, Address, Port);
        Worker.SetAllowed(true);
    }

    /// <summary>
    /// While this is closed, a copy to this PC stands still just before its first file. So a test can do something in the middle of
    /// a copy, however fast the computer is that runs it.
    /// </summary>
    public ManualResetEventSlim CopyGate { get; } = new(true);
    public bool IsAtGate => _isAtGate;
    public Action? BeforeCopy { get; set; }
    private volatile bool _isAtGate;

    public void RestartClient()
    {
        var old = Worker;
        old.Dispose();
        CopyGate.Set();
        SpinWait.SpinUntil(() => !old.IsBusy, TimeSpan.FromSeconds(10)); // on a real PC nothing of the old program is left either
        Worker = new GameWorker(this, Address, Port);
        Worker.SetAllowed(true);
    }

    public string PathOf(string game, string file) => Path.Combine(GamesRoot, game, file);

    public void Write(string game, string file, byte[] data)
    {
        var path = PathOf(game, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 5, 17, 12, 30, 0, DateTimeKind.Utc));
    }

    public List<GameShortcut> ShortcutsOf(string game) => Shortcuts.TryGetValue(game, out var list) ? list : new();
    public void PlaceShortcuts(string game, List<GameShortcut> shortcuts) => Placed.AddRange(shortcuts.Select(s => $"{game}: {s.Name}"));
    public int Scans { get; private set; }
    public VirusScanResult Scan(string folder, CancellationToken stop)
    {
        Scans++;
        return ScanResult;
    }

    public void AllowIncoming() => FirewallOpened++;

    /// <summary>Asked once per copy, right before the first file.</summary>
    public long FreeBytes()
    {
        _isAtGate = true;
        CopyGate.Wait(TimeSpan.FromMinutes(1));
        _isAtGate = false;
        BeforeCopy?.Invoke();
        return Free;
    }

    public int Flushed { get; private set; }
    public Action? Flushing { get; set; }
    public void FlushDisk()
    {
        Flushed++;
        Flushing?.Invoke();
    }

    public List<GameHelper> MissingHelpers() => Missing.ToList();

    public Task<(bool Installed, bool NeedsRestart, string Error)> InstallAsync(GameHelper helper, GameHelperFile file, CancellationToken stop)
    {
        Installing?.Invoke(helper);
        if (FailsToInstall.Contains(helper.Id))
            return Task.FromResult((false, false, "exit code 1603"));
        Missing.RemoveAll(h => h.Id == helper.Id);
        return Task.FromResult((true, helper.Id == GameHelpers.DirectXId, ""));
    }

    public void Log(string context, string message) { lock (Lines) Lines.Add($"{context}: {message}"); }

    // ---- what the server does ----

    public GameWorkAnswer Start(GameWorkOrder order)
    {
        var json = JsonSerializer.Serialize(order);
        return Worker.Start(json, GameWorkSigning.SignOrder(TokenHash, json));
    }

    public GameWorkAnswer Offer(GameOffer offer)
    {
        var json = JsonSerializer.Serialize(offer);
        return Worker.Offer(json, GameWorkSigning.SignOffer(TokenHash, json));
    }

    public async Task<GameWorkStatus> FinishAsync()
    {
        for (var i = 0; i < 1500; i++)
        {
            if (Worker.Status() is { State: not GameWorkState.Running } status)
                return status;
            await Task.Delay(20);
        }

        throw new TimeoutException("The work did not finish within 30 s.");
    }

    /// <summary>Waits until so much of a game is here. Ends at once when the work ends before that, for example because the disk is full.</summary>
    public async Task CopiedAsync(long bytes)
    {
        var waited = Stopwatch.StartNew();
        while (Worker.Status() is { State: GameWorkState.Running } status && status.DoneBytes < bytes && waited.Elapsed < TimeSpan.FromSeconds(30))
            await Task.Delay(1);

        var now = Worker.Status();
        Assert.True(now.State == GameWorkState.Running && now.DoneBytes >= bytes, $"{now.State} {now.Problem} {now.Detail}, {now.DoneBytes} bytes");
    }

    public async Task<GameWorkStatus> PrepareAsync(string game)
    {
        Assert.Equal(GameWorkAnswer.Accepted, Start(new GameWorkOrder { Id = Guid.NewGuid().ToString("N"), Kind = GameWorkKind.Prepare, Game = game }));
        return await FinishAsync();
    }

    /// <summary>Lets <paramref name="to"/> copy a game from this PC; returns without waiting for the end.</summary>
    public string SendTo(TestPc to, string game, string manifestSha256)
    {
        var id = Guid.NewGuid().ToString("N");
        Assert.Equal(GameWorkAnswer.Accepted, Offer(new GameOffer { Id = id, Game = game, ManifestSha256 = manifestSha256, ReceiverAddress = to.Address.ToString() }));
        Assert.Equal(GameWorkAnswer.Accepted, to.Start(new GameWorkOrder
        {
            Id = id, Kind = GameWorkKind.Receive, Game = game, ManifestSha256 = manifestSha256, SenderAddress = Address.ToString(),
        }));
        return id;
    }

    public void Dispose()
    {
        Worker.Dispose();
        CopyGate.Set();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { }
    }
}
