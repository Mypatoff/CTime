using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Server.Data;
using ClubControl.Server.Data.Models;
using ClubControl.Shared;
using ClubControl.Shared.Games;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClubControl.Server.Services.Games;

/// <summary>
/// "Send games" and "Install game helpers" (SPEC 7e): one job at a time, for many PCs. Every two seconds it asks the PCs how far
/// they are and gives the free ones their next piece of work. A PC that is off or in use just waits; the job goes on with it as
/// soon as it is locked again. Kept in memory only: after a server restart the admin starts it again, and files that are already
/// there are not copied a second time.
/// </summary>
public sealed class GameJobService
{
    /// <summary>Pause between two rounds of questions. Shorter only in tests.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A PC that said "not now" is left alone for this long. The panel sees it as locked, but staff may have opened the password
    /// window there, or it is updating itself. Without the pause it would be the first choice again every time, and all others would wait.
    /// </summary>
    public TimeSpan NotNowPause { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>A job for the helpers has only this one item.</summary>
    public const string HelpersItem = "helpers";

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ListTimeout = TimeSpan.FromMinutes(2);   // counting 100 000 files on an old disk
    private static readonly TimeSpan GiveUpSilentPc = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan AskWaitingPcs = TimeSpan.FromSeconds(15); // so that they do not switch themselves off
    private static readonly TimeSpan AvoidPair = TimeSpan.FromMinutes(1);
    private const int MaxAttempts = 5;
    private const int MaxChanges = 3;                                          // then somebody is using the game on the first PC
    private const int HelpersAtOnce = 4;                                       // they all download from this server

    private sealed class Item
    {
        public required string Name { get; init; }
        public long Bytes { get; set; }
        public GameItemState State { get; set; }
        public double Percent { get; set; }
        public bool IsScanning { get; set; }
        public VirusScanResult? Scan { get; set; }
        public HashSet<string> ApprovedThreats { get; } = new(); // "send anyway" is only for what the admin has seen
        public GameWorkProblem Problem { get; set; }
        public string Detail { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public int Changes { get; set; }
        public bool FailureLogged { get; set; }
        public HashSet<int> Owners { get; set; } = new();
        public List<GameHelperFile> Helpers { get; set; } = new();
        public bool IsOut => State is GameItemState.LeftOut or GameItemState.Failed;
    }

    /// <summary>One item on one PC.</summary>
    private sealed class Part
    {
        public bool Done { get; set; }
        public GameWorkProblem Problem { get; set; }
        public string Detail { get; set; } = "";
        public int Attempts { get; set; }
        public long BestBytes { get; set; }
        public bool IsOpen => !Done && Problem == GameWorkProblem.None;
    }

    private sealed class Work
    {
        public required string Id { get; init; }
        public required GameWorkKind Kind { get; init; }
        public required Item Item { get; init; }
        public int? From { get; init; }
        public string Sha256 { get; init; } = "";
        public DateTime LastAnswerUtc { get; set; }
        public GameWorkStatus Status { get; set; } = new();
        public Queue<(DateTime AtUtc, long Bytes)> Samples { get; } = new();
    }

    private sealed class Member
    {
        public required int PcId { get; init; }
        public PcFacts? Facts { get; set; }
        public Dictionary<Item, Part> Parts { get; } = new(); // empty for the PC the games come from
        public Work? Work { get; set; }
        public DateTime LastAskedUtc { get; set; }
        public DateTime NotNowUntilUtc { get; set; }
        public bool NeedsRestart { get; set; }
        public List<string> InstalledHelpers { get; } = new();
        public bool ResultLogged { get; set; }
    }

    private sealed class Job
    {
        public required GameJobKind Kind { get; init; }
        public required List<Item> Items { get; init; }
        public required List<Member> Members { get; init; }
        public Member? Source { get; init; }
        public Dictionary<(int From, int To), DateTime> Avoid { get; } = new();
        public CancellationTokenSource Stop { get; } = new();
    }

    private sealed record PcFacts(int Id, Guid MachineGuid, int? Number, string Name, PcState State, bool IsOnline, string IpAddress, string? TokenHash);

    private readonly IServiceScopeFactory _scopes;
    private readonly IPcLink _link;
    private readonly IGameHelperFiles _helperFiles;
    private readonly object _lock = new();
    private readonly ConcurrentQueue<(string Game, bool Send)> _decisions = new();
    private Job? _job;

    public GameJobService(IServiceScopeFactory scopes, IPcLink link, IGameHelperFiles helperFiles)
    {
        _scopes = scopes;
        _link = link;
        _helperFiles = helperFiles;
    }

    /// <summary>The running job, or the last one; null when there was none since the server started.</summary>
    public GameJobView? View { get; private set; }

    /// <summary>The games of a connected PC. Errors as in <see cref="IPcLink.AskAsync{T}"/>.</summary>
    public Task<List<GameInfo>> ListGamesAsync(Guid machineGuid) =>
        _link.AskAsync<List<GameInfo>>(machineGuid, ListTimeout, HubMethodNames.ListGames);

    /// <summary>False when another job is still running.</summary>
    public bool StartSending(int sourcePcId, IEnumerable<GameInfo> games, IEnumerable<int> toPcIds)
    {
        var items = games.Select(game => new Item { Name = game.Name, Bytes = game.Bytes }).ToList();
        var source = new Member { PcId = sourcePcId };
        var members = toPcIds.Where(id => id != sourcePcId).Distinct().Select(id => new Member { PcId = id }).ToList();
        return Start(new Job { Kind = GameJobKind.SendGames, Items = items, Members = members.Prepend(source).ToList(), Source = source });
    }

    /// <summary>False when another job is still running.</summary>
    public bool StartHelpers(IEnumerable<int> pcIds) => Start(new Job
    {
        Kind = GameJobKind.InstallHelpers,
        Items = new List<Item> { new() { Name = HelpersItem } },
        Members = pcIds.Distinct().Select(id => new Member { PcId = id }).ToList(),
    });

    private bool Start(Job job)
    {
        foreach (var member in job.Members.Where(m => m != job.Source))
        foreach (var item in job.Items)
            member.Parts[item] = new Part();

        lock (_lock)
        {
            if (_job is not null)
                return false;

            _decisions.Clear();
            _job = job;
            View = MakeView(job, isRunning: true, DateTime.UtcNow);
        }

        // Many PCs are asked at the same time, but this scheduler handles their answers one after the other, so nothing below needs
        // a lock although several answers change the same lists.
        var oneAtATime = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        _ = Task.Factory.StartNew(() => RunAsync(job), CancellationToken.None, TaskCreationOptions.DenyChildAttach, oneAtATime);
        return true;
    }

    /// <summary>Ends the job. What a PC has copied so far stays for the next time.</summary>
    public void Stop()
    {
        lock (_lock)
            _job?.Stop.Cancel();
    }

    /// <summary>The admin's answer to a virus warning.</summary>
    public void Decide(string game, bool send) => _decisions.Enqueue((game, send));

    private async Task RunAsync(Job job)
    {
        try
        {
            await LogAsync(job.Kind == GameJobKind.SendGames
                ? $"Sending {string.Join(", ", job.Items.Select(i => GameRoots.Label(i.Name)))} to {job.Members.Count - 1} PC(s)"
                : $"Installing Visual C++ and DirectX on {job.Members.Count} PC(s) where they are missing", job.Source?.PcId);

            while (!job.Stop.IsCancellationRequested && !IsFinished(job))
            {
                try
                {
                    await TickAsync(job, DateTime.UtcNow);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ServerLog.Error("GameJobService", ex); // one bad round must not end the job for all PCs
                }

                View = MakeView(job, isRunning: true, DateTime.UtcNow);
                if (!IsFinished(job))
                    await Task.Delay(Interval, job.Stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // the admin pressed Stop
        }
        catch (Exception ex)
        {
            ServerLog.Error("GameJobService.Run", ex);
        }

        var stopped = job.Stop.IsCancellationRequested;
        await Task.WhenAll(job.Members.Where(m => m.Work is not null).Select(m => EndWorkAsync(job, m)));
        await LogFailedItemsAsync(job);
        await LogAsync(stopped ? "Stopped by the admin" : job.Items.All(i => i.State == GameItemState.Failed) ? "Ended, nothing could be done" : "Finished on all PCs", null);
        lock (_lock) // last of all: whoever sees that the job has ended can be sure that nothing of it still runs
        {
            View = MakeView(job, isRunning: false, DateTime.UtcNow) with { WasStopped = stopped };
            _job = null;
        }
    }

    private static bool IsFinished(Job job) => job.Members.All(m => m.Work is null && IsFinished(m));

    /// <summary>Nothing left for this PC: every item has arrived, failed for good, or was left out.</summary>
    private static bool IsFinished(Member member) => member.Parts.All(part => part.Key.IsOut || !part.Value.IsOpen);

    private async Task TickAsync(Job job, DateTime now)
    {
        while (_decisions.TryDequeue(out var decision))
        {
            if (job.Items.FirstOrDefault(i => i.Name == decision.Game && i.State == GameItemState.NeedsDecision) is { } item)
            {
                if (decision.Send)
                    item.ApprovedThreats.UnionWith(item.Scan!.Threats);
                item.State = decision.Send ? GameItemState.Ready : GameItemState.LeftOut;
            }
        }

        await ReadFactsAsync(job);
        await Task.WhenAll(job.Members.Where(m => ShouldAsk(job, m, now)).Select(m => AskAsync(job, m, now)));

        if (job.Kind == GameJobKind.SendGames)
        {
            await PrepareNextAsync(job, now);
            await SendNextAsync(job, now);
        }
        else
        {
            if (job.Items[0].State == GameItemState.ToPrepare)
                _ = GetHelperFilesAsync(job, job.Items[0]); // takes minutes the first time; the rounds go on meanwhile
            await InstallNextAsync(job, now);
        }

        await LogFailedItemsAsync(job);
        foreach (var member in job.Members.Where(m => !m.ResultLogged && m.Parts.Count > 0 && IsFinished(m)).ToList())
        {
            member.ResultLogged = true;
            await LogResultAsync(job, member);
        }
    }

    // ---- what the PCs are doing ----

    private async Task ReadFactsAsync(Job job)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var ids = job.Members.Select(m => m.PcId).ToList();
        var facts = await db.Pcs.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new PcFacts(p.Id, p.MachineGuid, p.Number, p.Name == "" ? p.Hostname : p.Name, p.State, p.IsOnline, p.IpAddress, p.AuthTokenHash))
            .ToDictionaryAsync(p => p.Id);

        foreach (var member in job.Members)
            member.Facts = facts.GetValueOrDefault(member.PcId);
    }

    /// <summary>Connected, locked, and nobody is on the way to play on it: it may work.</summary>
    private bool IsFree(Member member) =>
        member.Facts is { IsOnline: true, State: PcState.Locked, TokenHash: not null } facts && _link.IsConnected(facts.MachineGuid)
        && member.NotNowUntilUtc <= DateTime.UtcNow;

    /// <summary>
    /// A PC that is asked does not switch itself off. So not those that can do nothing now: when only PCs that are off still need
    /// a game, nobody has to stay on all night for them.
    /// </summary>
    private static bool IsNeeded(Job job, Member member) =>
        member.Work is not null || (member == job.Source
            ? job.Items.Any(i => i.State is GameItemState.ToPrepare or GameItemState.Preparing) || job.Members.Any(m => !IsFinished(m) && IsOn(m))
            : !IsFinished(member) && (job.Source is null || job.Members.Any(m => m != member && IsOn(m) && (m == job.Source || job.Items.Any(i => i.Owners.Contains(m.PcId))))));

    private static bool IsOn(Member member) => member.Facts is { IsOnline: true };

    private bool ShouldAsk(Job job, Member member, DateTime now) =>
        member.Facts is not null && IsNeeded(job, member) && (member.Work is not null || now - member.LastAskedUtc > AskWaitingPcs);

    private async Task AskAsync(Job job, Member member, DateTime now)
    {
        member.LastAskedUtc = now;
        GameWorkStatus status;
        try
        {
            status = await _link.AskAsync<GameWorkStatus>(member.Facts!.MachineGuid, AnswerTimeout, HubMethodNames.GetGameWork);
        }
        catch (Exception ex)
        {
            if (PcLink.IsOldClient(ex))
                FailAll(job, member, GameWorkProblem.OldClient);
            else if (member.Work is { } silent && now - silent.LastAnswerUtc > GiveUpSilentPc)
                await EndWorkAsync(job, member); // switched off, most likely; it goes on when it is back
            return;
        }

        if (member.Work is not { } work)
            return;

        if (status.Id != work.Id)
        {
            // Its client was restarted in the meantime. What it copied is still there.
            await EndWorkAsync(job, member);
            CountAttempt(member, work, GameWorkProblem.ConnectionLost, "");
            return;
        }

        work.LastAnswerUtc = now;
        work.Status = status;
        work.Samples.Enqueue((now, status.DoneBytes));
        while (work.Samples.Count > 6)
            work.Samples.Dequeue();

        if (status.State == GameWorkState.Running)
        {
            if (work.Kind == GameWorkKind.Prepare)
                (work.Item.IsScanning, work.Item.Percent) = (status.IsScanning, Share(status.DoneBytes, status.TotalBytes));
            return;
        }

        await EndWorkAsync(job, member);

        // Also when a player came in between: what was installed by then is not reported again.
        member.InstalledHelpers.AddRange(status.InstalledHelpers);
        member.NeedsRestart |= status.NeedsRestart;
        if (status.State == GameWorkState.Paused)
            return; // the PC is needed; it gets the same work again when it is free

        switch (work.Kind)
        {
            case GameWorkKind.Prepare:
                FinishPreparing(job, work, status);
                break;
            case GameWorkKind.Receive when status.State == GameWorkState.Done && work.Sha256 != work.Item.Sha256:
                break; // the game was changed meanwhile: it gets the difference next
            case GameWorkKind.Receive when status.State == GameWorkState.Done:
                member.Parts[work.Item].Done = true;
                work.Item.Owners.Add(member.PcId); // from now on it helps to send this game
                break;
            case GameWorkKind.Receive:
                FinishFailedCopy(job, member, work, status, now);
                break;
            case GameWorkKind.InstallHelpers:
                if (status.State == GameWorkState.Done)
                    member.Parts[work.Item].Done = true;
                else
                    (member.Parts[work.Item].Problem, member.Parts[work.Item].Detail) = (status.Problem, status.Detail);
                break;
        }
    }

    /// <summary>The PC has no work any more; the PC it copied from stops offering it.</summary>
    private async Task EndWorkAsync(Job job, Member member)
    {
        if (member.Work is not { } work)
            return;

        member.Work = null;
        if (work.Kind == GameWorkKind.Prepare && work.Item.State == GameItemState.Preparing)
            work.Item.State = GameItemState.ToPrepare;

        var others = new[] { member, job.Members.FirstOrDefault(m => m.PcId == work.From) };
        await Task.WhenAll(others.OfType<Member>().Select(m => TellToStopAsync(m, work.Id)));
    }

    private async Task TellToStopAsync(Member member, string id)
    {
        try
        {
            if (member.Facts is { } facts)
                await _link.AskAsync<bool>(facts.MachineGuid, AnswerTimeout, HubMethodNames.StopGameWork, id);
        }
        catch (Exception)
        {
            // Not reachable: it notices by itself that the other PC is gone.
        }
    }

    private static void FailAll(Job job, Member member, GameWorkProblem problem)
    {
        if (member == job.Source)
        {
            foreach (var item in job.Items.Where(i => i.State is GameItemState.ToPrepare or GameItemState.Preparing))
                (item.State, item.Problem) = (GameItemState.Failed, problem);
            return;
        }

        foreach (var part in member.Parts.Values.Where(p => p.IsOpen))
            part.Problem = problem;
    }

    // ---- sending games ----

    private static void FinishPreparing(Job job, Work work, GameWorkStatus status)
    {
        var item = work.Item;
        item.IsScanning = false;
        if (status.State == GameWorkState.Failed)
        {
            (item.State, item.Problem, item.Detail) = (GameItemState.Failed, status.Problem, status.Detail);
            return;
        }

        if (item.Sha256 != status.ManifestSha256)
        {
            // Another version than before: only the first PC has it, and those that were done get the difference.
            item.Owners = new HashSet<int>();
            foreach (var member in job.Members.Where(m => m.Parts.TryGetValue(item, out var part) && part.Done))
                (member.Parts[item].Done, member.ResultLogged) = (false, false);
        }

        item.Sha256 = status.ManifestSha256;
        item.Owners.Add(job.Source!.PcId);
        item.Bytes = status.TotalBytes;
        item.Percent = 1;
        item.Scan = status.Scan;
        item.State = item.Scan is { } scan && scan.Threats.Except(item.ApprovedThreats).Any() ? GameItemState.NeedsDecision : GameItemState.Ready;
    }

    private static void FinishFailedCopy(Job job, Member member, Work work, GameWorkStatus status, DateTime now)
    {
        var part = member.Parts[work.Item];
        switch (status.Problem)
        {
            case GameWorkProblem.CannotConnect:
                job.Avoid[(work.From!.Value, member.PcId)] = now + AvoidPair; // perhaps another PC can be reached
                CountAttempt(member, work, status.Problem, status.Detail);
                break;
            case GameWorkProblem.ConnectionLost:
                CountAttempt(member, work, status.Problem, status.Detail);
                break;
            case GameWorkProblem.FilesChanged:
                // Somebody changed the game since its list was made. On the first PC that means: make the list again.
                work.Item.Owners.Remove(work.From!.Value);
                if (work.From == job.Source!.PcId && work.Item.State == GameItemState.Ready)
                {
                    // Not for ever: a game that is open there changes its files all the time, and every new list is a new virus scan.
                    if (++work.Item.Changes < MaxChanges)
                        work.Item.State = GameItemState.ToPrepare;
                    else
                        (work.Item.State, work.Item.Problem, work.Item.Detail) = (GameItemState.Failed, status.Problem, status.Detail);
                }
                CountAttempt(member, work, status.Problem, status.Detail);
                break;
            default:
                (part.Problem, part.Detail) = (status.Problem, status.Detail);
                break;
        }
    }

    /// <summary>A copy that failed for a passing reason is tried again, unless it never gets any further.</summary>
    private static void CountAttempt(Member member, Work work, GameWorkProblem problem, string detail)
    {
        if (!member.Parts.TryGetValue(work.Item, out var part))
            return; // the PC the games come from

        if (work.Status.DoneBytes > part.BestBytes)
        {
            part.BestBytes = work.Status.DoneBytes;
            part.Attempts = 0;
        }

        if (++part.Attempts >= MaxAttempts)
            (part.Problem, part.Detail) = (problem, detail);
    }

    private async Task PrepareNextAsync(Job job, DateTime now)
    {
        var source = job.Source!;

        // The first PC has lost its list (its client was restarted). The others that have the game send it meanwhile; only when none
        // of them can, the first PC reads the whole game again.
        foreach (var game in job.Items.Where(i => i.State == GameItemState.Ready && !i.Owners.Contains(source.PcId)
                     && job.Members.Any(m => m.Parts.TryGetValue(i, out var part) && part.IsOpen)
                     && !job.Members.Any(m => i.Owners.Contains(m.PcId) && IsFree(m))))
            game.State = GameItemState.ToPrepare;

        if (source.Work is not null || !IsFree(source) || job.Items.FirstOrDefault(i => i.State == GameItemState.ToPrepare) is not { } item)
            return;

        if (await GiveAsync(job, source, item, new GameWorkOrder { Kind = GameWorkKind.Prepare, Game = item.Name }, null, now))
            (item.State, item.Percent) = (GameItemState.Preparing, 0);
    }

    private async Task SendNextAsync(Job job, DateTime now)
    {
        var items = job.Items.Where(i => i.State == GameItemState.Ready).ToDictionary(i => i.Name);
        // Not to a PC that is still sending an older version of the same game: its files are in use.
        var beingSent = job.Members.Where(m => m.Work?.From is not null).Select(m => (m.Work!.From!.Value, m.Work.Item)).ToHashSet();
        var missing = job.Members.SelectMany(m => m.Parts.Where(p => p.Value.IsOpen && items.ContainsKey(p.Key.Name) && !beingSent.Contains((m.PcId, p.Key)))
            .Select(p => (m.PcId, p.Key.Name))).ToList();
        if (missing.Count == 0)
            return;

        var free = job.Members.Where(IsFree).ToList();
        var sending = job.Members.Select(m => m.Work?.From).OfType<int>().ToHashSet();
        var transfers = GameSendPlan.Next(missing, items.ToDictionary(i => i.Key, i => i.Value.Owners),
            freeToReceive: free.Where(m => m.Work is null && m != job.Source).Select(m => m.PcId).ToHashSet(),
            freeToSend: free.Where(m => !sending.Contains(m.PcId)).Select(m => m.PcId).ToHashSet(),
            avoid: job.Avoid.Where(a => a.Value > now).Select(a => a.Key).ToHashSet());

        await Task.WhenAll(transfers.Select(t => StartTransferAsync(job, t, items[t.Game], now)));
    }

    private async Task StartTransferAsync(Job job, GameTransfer transfer, Item item, DateTime now)
    {
        var from = job.Members.First(m => m.PcId == transfer.From);
        var to = job.Members.First(m => m.PcId == transfer.To);
        var id = Guid.NewGuid().ToString("N");

        var offer = JsonSerializer.Serialize(new GameOffer { Id = id, Game = item.Name, ManifestSha256 = item.Sha256, ReceiverAddress = to.Facts!.IpAddress });
        switch (await OrderAsync(job, from, HubMethodNames.OfferGame, offer, GameWorkSigning.SignOffer(from.Facts!.TokenHash!, offer)))
        {
            case GameWorkAnswer.Accepted:
                break;
            case GameWorkAnswer.NotReady:
                item.Owners.Remove(from.PcId); // its client was restarted, so it does not have the list any more
                return;
            case GameWorkAnswer.CannotSend:
                job.Avoid[(from.PcId, to.PcId)] = now + AvoidPair;
                CountAttempt(to, new Work { Id = id, Kind = GameWorkKind.Receive, Item = item }, GameWorkProblem.CannotConnect, from.Facts.IpAddress);
                return;
            default:
                return; // not now: next round
        }

        var order = new GameWorkOrder { Kind = GameWorkKind.Receive, Game = item.Name, ManifestSha256 = item.Sha256, SenderAddress = from.Facts.IpAddress };
        if (!await GiveAsync(job, to, item, order, from.PcId, now, id))
            await TellToStopAsync(from, id);
    }

    // ---- installing helpers ----

    private async Task GetHelperFilesAsync(Job job, Item item)
    {
        item.State = GameItemState.Preparing;
        try
        {
            item.Helpers = await _helperFiles.GetAsync(percent => item.Percent = percent, job.Stop.Token);
            item.State = GameItemState.Ready;
        }
        catch (OperationCanceledException) when (job.Stop.IsCancellationRequested)
        {
            // the admin pressed Stop
        }
        catch (Exception ex)
        {
            ServerLog.Error("GameJobService.GetHelperFiles", ex);
            (item.Problem, item.Detail, item.State) = (GameWorkProblem.CannotDownload, ex.Message, GameItemState.Failed);
        }
    }

    private async Task InstallNextAsync(Job job, DateTime now)
    {
        var item = job.Items[0];
        if (item.State != GameItemState.Ready)
            return;

        var next = job.Members.Where(m => m.Work is null && m.Parts[item].IsOpen && IsFree(m))
            .Take(Math.Max(0, HelpersAtOnce - job.Members.Count(m => m.Work is not null))).ToList();
        await Task.WhenAll(next.Select(m => GiveAsync(job, m, item, new GameWorkOrder { Kind = GameWorkKind.InstallHelpers, Helpers = item.Helpers }, null, now)));
    }

    // ---- giving orders ----

    private async Task<bool> GiveAsync(Job job, Member member, Item item, GameWorkOrder order, int? from, DateTime now, string? id = null)
    {
        order.Id = id ?? Guid.NewGuid().ToString("N");
        var json = JsonSerializer.Serialize(order);
        if (await OrderAsync(job, member, HubMethodNames.StartGameWork, json, GameWorkSigning.SignOrder(member.Facts!.TokenHash!, json)) != GameWorkAnswer.Accepted)
            return false;

        member.Work = new Work { Id = order.Id, Kind = order.Kind, Item = item, From = from, Sha256 = order.ManifestSha256, LastAnswerUtc = now };
        return true;
    }

    private async Task<GameWorkAnswer> OrderAsync(Job job, Member member, string method, string json, string signature)
    {
        try
        {
            var answer = await _link.AskAsync<GameWorkAnswer>(member.Facts!.MachineGuid, AnswerTimeout, method, json, signature);
            if (answer == GameWorkAnswer.Refused)
                ServerLog.Info("GameJobService", $"PC #{member.Facts.Number} refused {method}: its token does not fit.");
            if (answer is GameWorkAnswer.Refused or GameWorkAnswer.NotNow)
                member.NotNowUntilUtc = DateTime.UtcNow + NotNowPause;
            return answer;
        }
        catch (Exception ex)
        {
            if (PcLink.IsOldClient(ex))
                FailAll(job, member, GameWorkProblem.OldClient);
            member.NotNowUntilUtc = DateTime.UtcNow + NotNowPause;
            return GameWorkAnswer.NotNow;
        }
    }

    // ---- telling the admin ----

    /// <summary>What could not be sent to anybody. The window may be closed by now, so it has to be in the event log.</summary>
    private async Task LogFailedItemsAsync(Job job)
    {
        foreach (var item in job.Items.Where(i => i.State == GameItemState.Failed && !i.FailureLogged).ToList())
        {
            item.FailureLogged = true;
            await LogAsync($"{(job.Kind == GameJobKind.SendGames ? $"{GameRoots.Label(item.Name)} cannot be sent" : "Visual C++ and DirectX cannot be installed")}: {item.Problem} {item.Detail}".TrimEnd(),
                job.Source?.PcId, EventType.Warning);
        }
    }

    private async Task LogResultAsync(Job job, Member member)
    {
        var done = job.Kind == GameJobKind.SendGames
            ? member.Parts.Where(p => p.Value.Done).Select(p => GameRoots.Label(p.Key.Name)).ToList()
            : member.InstalledHelpers;
        var failed = member.Parts.Where(p => p.Value.Problem != GameWorkProblem.None && !p.Key.IsOut).ToList();

        if (done.Count > 0)
            await LogAsync($"{(job.Kind == GameJobKind.SendGames ? "Got" : "Installed")} {string.Join(", ", done)}{(member.NeedsRestart ? " (restart the PC once)" : "")}", member.PcId);
        else if (job.Kind == GameJobKind.InstallHelpers && member.Parts.Values.Any(p => p.Done))
            await LogAsync("Visual C++ and DirectX were already installed", member.PcId);

        foreach (var (item, part) in failed)
            await LogAsync($"{(job.Kind == GameJobKind.SendGames ? $"{GameRoots.Label(item.Name)} was not copied" : "Not everything was installed")}: {part.Problem} {part.Detail}".TrimEnd(), member.PcId, EventType.Warning);
    }

    private async Task LogAsync(string message, int? pcId, EventType type = EventType.Games)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
            db.EventLogEntries.Add(new EventLogEntry { Type = type, PcId = pcId, Message = message });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            ServerLog.Error("GameJobService.Log", ex);
        }
    }

    private static double Share(long done, long total) => total <= 0 ? 0 : Math.Clamp((double)done / total, 0, 1);

    private GameJobView MakeView(Job job, bool isRunning, DateTime now)
    {
        var sending = job.Members.Select(m => m.Work?.From).OfType<int>().ToHashSet();
        var rows = job.Members.Select(m => MakeRow(job, m, sending.Contains(m.PcId))).ToList();
        var targets = rows.Where(r => r.State != GameRowState.Source && r.PcId != job.Source?.PcId).ToList();

        return new GameJobView(job.Kind, isRunning, false, targets.Count == 0 ? 0 : targets.Average(r => r.Percent),
            job.Items.Select(i => new GameJobItem(i.Name, i.State, i.Percent, i.IsScanning, i.Scan, i.Problem, i.Detail)).ToList(), rows);
    }

    private GameJobRow MakeRow(Job job, Member member, bool isSending)
    {
        var parts = member.Parts.Where(p => !p.Key.IsOut).ToList();
        var failed = parts.FirstOrDefault(p => p.Value.Problem != GameWorkProblem.None);
        var nothingToSend = parts.Count == 0 && member != job.Source && job.Items.Any(i => i.State == GameItemState.Failed);
        var work = member.Work;

        var state = work?.Kind switch
        {
            GameWorkKind.Prepare => GameRowState.Preparing,
            GameWorkKind.Receive => GameRowState.Copying,
            GameWorkKind.InstallHelpers => GameRowState.Installing,
            _ => member == job.Source ? IdleState(member, GameRowState.Source)
                : parts.Any(p => p.Value.IsOpen) ? IdleState(member, GameRowState.Waiting)
                : failed.Value is not null || nothingToSend ? GameRowState.Failed
                : GameRowState.Done,
        };

        double percent;
        if (work?.Kind == GameWorkKind.Prepare)
            percent = Share(work.Status.DoneBytes, work.Status.TotalBytes);
        else if (job.Kind == GameJobKind.InstallHelpers)
            percent = state == GameRowState.Done ? 1 : Share(work?.Status.DoneBytes ?? 0, work?.Status.TotalBytes ?? 0);
        else
            percent = state == GameRowState.Done ? 1 : Share(
                parts.Where(p => p.Value.Done).Sum(p => p.Key.Bytes) + (work?.Status.DoneBytes ?? 0), parts.Sum(p => p.Key.Bytes));

        var speed = 0.0;
        if (work?.Kind == GameWorkKind.Receive && work.Samples.Count > 1)
        {
            var (first, last) = (work.Samples.First(), work.Samples.Last());
            speed = Math.Max(0, (last.Bytes - first.Bytes) / Math.Max(0.1, (last.AtUtc - first.AtUtc).TotalSeconds));
        }

        return new GameJobRow(member.PcId, member.Facts?.Number, member.Facts?.Name ?? "", state,
            work is null ? "" : work.Kind == GameWorkKind.InstallHelpers ? work.Status.CurrentHelper : work.Item.Name, percent, speed,
            job.Kind == GameJobKind.SendGames ? parts.Where(p => p.Value.Done).Select(p => p.Key.Name).ToList() : member.InstalledHelpers.ToList(),
            failed.Value?.Problem ?? GameWorkProblem.None, failed.Value is { } f && job.Kind == GameJobKind.SendGames ? $"{GameRoots.Label(failed.Key.Name)}: {f.Detail}".TrimEnd(' ', ':') : failed.Value?.Detail ?? "",
            isSending, member.NeedsRestart);
    }

    private GameRowState IdleState(Member member, GameRowState whenFree) =>
        member.Facts is not { IsOnline: true } ? GameRowState.PcOff : IsFree(member) ? whenFree : GameRowState.PcInUse;
}
