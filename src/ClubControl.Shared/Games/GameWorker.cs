using System.Diagnostics;
using System.Text.Json;

namespace ClubControl.Shared.Games;

/// <summary>What copying games and installing helpers needs from Windows. The client has the real one, the tests a stand-in.</summary>
public interface IGamePc
{
    string GamesRoot { get; }

    /// <summary>This PC's secret; without it no order can be checked.</summary>
    string? Token { get; }

    /// <summary>The desktop shortcuts that start something in this game's folder.</summary>
    List<GameShortcut> ShortcutsOf(string game);
    void PlaceShortcuts(string game, List<GameShortcut> shortcuts);

    VirusScanResult Scan(string folder, CancellationToken stop);

    /// <summary>Lets the other PCs of the club's network through this PC's firewall, to the port games are sent from.</summary>
    void AllowIncoming();
    long FreeBytes();

    /// <summary>Everything written so far is really on the disk afterwards, as far as Windows allows it.</summary>
    void FlushDisk();

    bool IsAdministrator { get; }
    List<GameHelper> MissingHelpers();

    /// <summary>Gets the file from the server and installs it, without a window.</summary>
    Task<(bool Installed, bool NeedsRestart, string Error)> InstallAsync(GameHelper helper, GameHelperFile file, CancellationToken stop);

    void Log(string context, string message);
}

/// <summary>
/// Copies games and installs helpers on one gaming PC, one thing at a time, when the server says so. Works only while nobody
/// needs the PC (<see cref="SetAllowed"/>). The server asks for the <see cref="Status"/> and decides what comes next.
/// </summary>
public sealed class GameWorker : IDisposable
{
    /// <summary>The server asks every few seconds while it has work for this PC, so silence means that it has none any more.</summary>
    private static readonly TimeSpan NeededFor = TimeSpan.FromMinutes(1);

    private readonly IGamePc _pc;
    private readonly GameSender _sender;
    private readonly int _port;
    private readonly System.Net.IPAddress? _address;
    private readonly GameManifestBuilder _builder = new();

    // The games this PC has complete, by the checksum of their list: it can send these on to others.
    private readonly Dictionary<string, (byte[] Bytes, GameManifest Manifest)> _ready = new();

    private readonly object _lock = new();
    private GameWorkStatus _status = new();
    private CancellationTokenSource? _stop;
    private GameReceiver? _receiver;
    private bool _allowed;
    private bool _firewallDone;
    private Stopwatch? _lastAsked;

    public GameWorker(IGamePc pc, System.Net.IPAddress? address = null, int port = GameSender.DefaultPort)
    {
        _pc = pc;
        _address = address;
        _port = port;
        _sender = new GameSender(pc.GamesRoot, (context, ex) => pc.Log(context, ex.Message), address, port);
    }

    /// <summary>Copying, sending or installing right now: do not restart this PC.</summary>
    public bool IsBusy
    {
        get { lock (_lock) return _stop is not null || _sender.IsSending; }
    }

    /// <summary>An installer is running, so its windows must not be closed.</summary>
    public bool IsInstalling
    {
        get { lock (_lock) return _status.CurrentHelper != ""; }
    }

    /// <summary>The server still has something for this PC: do not switch it off although nobody uses it.</summary>
    public bool IsNeeded
    {
        get { lock (_lock) return IsBusy || _lastAsked?.Elapsed < NeededFor; }
    }

    /// <summary>Called every second and whenever it changes: may this PC copy and install, or does somebody need it?</summary>
    public void SetAllowed(bool allowed)
    {
        lock (_lock)
        {
            _allowed = allowed;
            if (allowed)
            {
                _sender.CloseUnused(DateTime.UtcNow);
                return;
            }

            _stop?.Cancel();
            _sender.CloseAll();
        }
    }

    public List<GameInfo> ListGames() =>
        GameFolder.List(_pc.GamesRoot, game => _pc.ShortcutsOf(game).Select(s => GameEntries.NameOf(s.Name)).ToList());

    public GameWorkStatus Status()
    {
        lock (_lock)
        {
            _lastAsked = Stopwatch.StartNew();
            if (_receiver is { } receiver)
            {
                _status.DoneBytes = receiver.DoneBytes;
                _status.TotalBytes = receiver.TotalBytes;
            }

            // A copy, because the work goes on while the answer is on its way.
            return JsonSerializer.Deserialize<GameWorkStatus>(JsonSerializer.Serialize(_status))!;
        }
    }

    public GameWorkAnswer Offer(string json, string? signature)
    {
        if (_pc.Token is not { } token || !GameWorkSigning.VerifyOffer(token, json, signature))
            return GameWorkAnswer.Refused;

        var offer = JsonSerializer.Deserialize<GameOffer>(json)!;
        if (!_firewallDone)
        {
            _pc.AllowIncoming();
            _firewallDone = true;
        }

        lock (_lock)
        {
            if (!_allowed)
                return GameWorkAnswer.NotNow;
            if (!_ready.TryGetValue(offer.ManifestSha256, out var game))
                return GameWorkAnswer.NotReady;

            try
            {
                _sender.Open(offer, game.Bytes, game.Manifest);
                return GameWorkAnswer.Accepted;
            }
            catch (System.Net.Sockets.SocketException ex)
            {
                _pc.Log("GameWorker.Offer", ex.Message);
                return GameWorkAnswer.CannotSend;
            }
        }
    }

    public GameWorkAnswer Start(string json, string? signature)
    {
        if (_pc.Token is not { } token || !GameWorkSigning.VerifyOrder(token, json, signature))
            return GameWorkAnswer.Refused;

        var order = JsonSerializer.Deserialize<GameWorkOrder>(json)!;
        lock (_lock)
        {
            if (!_allowed || _stop is not null)
                return GameWorkAnswer.NotNow;

            _stop = new CancellationTokenSource();
            _status = new GameWorkStatus { Id = order.Id, State = GameWorkState.Running };
            _receiver = null;
            _ = Task.Run(() => RunAsync(order, _status, _stop.Token));
            return GameWorkAnswer.Accepted;
        }
    }

    /// <summary>Ends this piece of work, whether this PC receives or sends it.</summary>
    public void Stop(string id)
    {
        lock (_lock)
        {
            if (_status.Id == id)
                _stop?.Cancel();
        }

        _sender.Close(id);
    }

    private async Task RunAsync(GameWorkOrder order, GameWorkStatus status, CancellationToken stop)
    {
        var state = GameWorkState.Failed;
        var problem = GameWorkProblem.None;
        var detail = "";
        try
        {
            switch (order.Kind)
            {
                case GameWorkKind.Prepare:
                    Prepare(order, status, stop);
                    break;
                case GameWorkKind.Receive:
                    await ReceiveAsync(order, stop);
                    break;
                case GameWorkKind.InstallHelpers:
                    await InstallHelpersAsync(order, status, stop);
                    break;
                default:
                    throw new GameWorkException(GameWorkProblem.Other, "This PC's client is too old for that.");
            }

            state = GameWorkState.Done;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            state = GameWorkState.Paused;
        }
        catch (GameWorkException ex)
        {
            (problem, detail) = (ex.Problem, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (problem, detail) = (GameWorkProblem.CannotRead, ex.Message);
        }
        catch (Exception ex)
        {
            (problem, detail) = (GameWorkProblem.Other, ex.Message);
        }

        if (state == GameWorkState.Failed)
            _pc.Log("GameWorker", $"{order.Kind} {order.Game}: {problem} {detail}");

        lock (_lock)
        {
            if (_receiver is { } receiver)
                (status.DoneBytes, status.TotalBytes) = (receiver.DoneBytes, receiver.TotalBytes);
            _receiver = null;
            status.IsScanning = false;
            status.CurrentHelper = "";
            (status.State, status.Problem, status.Detail) = (state, problem, detail);
            _stop!.Dispose();
            _stop = null;
        }
    }

    // ---- the three kinds of work ----

    private void Prepare(GameWorkOrder order, GameWorkStatus status, CancellationToken stop)
    {
        lock (_lock)
            status.IsScanning = true;
        var scan = _pc.Scan(GameFolder.PathIn(_pc.GamesRoot, order.Game), stop);
        stop.ThrowIfCancellationRequested();

        lock (_lock)
            (status.IsScanning, status.Scan) = (false, scan);
        var manifest = _builder.Build(_pc.GamesRoot, order.Game, _pc.ShortcutsOf(order.Game), (done, total) =>
        {
            lock (_lock)
                (status.DoneBytes, status.TotalBytes) = (done, total);
        }, stop);

        var sha256 = Remember(manifest.ToBytes(), manifest);
        lock (_lock)
            (status.ManifestSha256, status.DoneBytes, status.TotalBytes) = (sha256, manifest.TotalBytes(), manifest.TotalBytes());
    }

    private async Task ReceiveAsync(GameWorkOrder order, CancellationToken stop)
    {
        var receiver = new GameReceiver(_pc.GamesRoot, order, _port, _pc.FreeBytes, _address, _pc.FlushDisk);
        lock (_lock)
            _receiver = receiver;

        var manifest = await receiver.RunAsync(stop);
        _pc.PlaceShortcuts(order.Game, manifest.Shortcuts);
        Remember(receiver.ManifestBytes, manifest);
    }

    private async Task InstallHelpersAsync(GameWorkOrder order, GameWorkStatus status, CancellationToken stop)
    {
        var missing = _pc.MissingHelpers().Where(helper => order.Helpers.Any(file => file.Id == helper.Id)).ToList();
        if (missing.Count > 0 && !_pc.IsAdministrator)
            throw new GameWorkException(GameWorkProblem.NeedsAdministrator, "");

        lock (_lock)
            status.TotalBytes = missing.Count;

        foreach (var helper in missing)
        {
            stop.ThrowIfCancellationRequested(); // only between two of them: an installer that is stopped halfway leaves a mess
            lock (_lock)
                status.CurrentHelper = helper.Name;

            var (installed, needsRestart, error) = await _pc.InstallAsync(helper, order.Helpers.First(file => file.Id == helper.Id), stop);
            lock (_lock)
            {
                status.DoneBytes++;
                status.NeedsRestart |= needsRestart;
                (installed ? status.InstalledHelpers : status.FailedHelpers).Add(helper.Name);
            }

            _pc.Log("GameHelpers", installed ? $"{helper.Name} installed" : $"{helper.Name} failed: {error}");
        }

        if (status.FailedHelpers.Count > 0)
            throw new GameWorkException(GameWorkProblem.InstallFailed, string.Join(", ", status.FailedHelpers));
    }

    private string Remember(byte[] manifestBytes, GameManifest manifest)
    {
        var sha256 = GameManifest.Sha256Of(manifestBytes);
        lock (_lock)
        {
            // One list per game: an older one describes files that are not there any more.
            foreach (var old in _ready.Where(entry => entry.Value.Manifest.Game.Equals(manifest.Game, StringComparison.OrdinalIgnoreCase)).Select(entry => entry.Key).ToList())
                _ready.Remove(old);
            _ready[sha256] = (manifestBytes, manifest);
        }

        return sha256;
    }

    public void Dispose()
    {
        lock (_lock)
            _stop?.Cancel();
        _sender.Dispose();
    }
}
