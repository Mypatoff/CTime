using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ClubControl.Server.Data;
using ClubControl.Server.Data.Models;
using ClubControl.Server.Hubs;
using ClubControl.Shared;
using ClubControl.Shared.Dto;
using ClubControl.Shared.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ClubControl.Server.Services;

/// <summary>
/// All session and billing logic (SPEC section 5). Pure arithmetic lives in
/// <see cref="BillingCalculator"/> (Shared, unit-tested); this class is the thin orchestration
/// layer that reads/writes the database, keeps <see cref="Pc.State"/> correct, logs events, and
/// pushes the resulting <see cref="ClientCommand"/> to whichever client is affected.
/// </summary>
public class SessionService
{
    private readonly ClubDbContext _db;
    private readonly IHubContext<ClubHub> _hub;

    public SessionService(ClubDbContext db, IHubContext<ClubHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    // ---- prepay ----

    public async Task StartPrepayByMoneyAsync(Guid machineGuid, int moneyUzs, string? note = null)
    {
        var pc = await GetReadyPcAsync(machineGuid);
        var tariff = await GetTariffAsync(pc.TariffId!.Value);

        // Range-valid is not enough on its own - see IsValidPrepayStart: a payment at or just above
        // MinPaymentUzs can still round down to 0 minutes if the tariff's minimum is below the cost
        // of a single minute. Reject before any session/event is persisted.
        if (!BillingCalculator.IsValidPrepayStart(moneyUzs, tariff.PricePerHourUzs, tariff.MinPaymentUzs, tariff.MaxPaymentUzs))
            throw new InvalidOperationException(
                $"Payment must be between {tariff.MinPaymentUzs} and {tariff.MaxPaymentUzs} UZS, and buy at least one minute.");

        var minutes = BillingCalculator.MinutesForMoney(moneyUzs, tariff.PricePerHourUzs);
        await StartPrepayAsync(pc, tariff, minutes, moneyUzs, note);
    }

    public async Task StartPrepayByTimeAsync(Guid machineGuid, int minutes, string? note = null)
    {
        var pc = await GetReadyPcAsync(machineGuid);
        var tariff = await GetTariffAsync(pc.TariffId!.Value);

        var price = BillingCalculator.PriceForMinutes(minutes, tariff.PricePerHourUzs);
        if (!BillingCalculator.IsValidPrepayPayment(price, tariff.MinPaymentUzs, tariff.MaxPaymentUzs))
            throw new InvalidOperationException($"That much time costs {price} UZS, outside {tariff.MinPaymentUzs}-{tariff.MaxPaymentUzs} UZS.");

        await StartPrepayAsync(pc, tariff, minutes, price, note);
    }

    private async Task StartPrepayAsync(Pc pc, Tariff tariff, int minutes, int paidUzs, string? note)
    {
        var now = DateTime.UtcNow;
        var session = new Session
        {
            PcId = pc.Id,
            Type = SessionType.Prepay,
            StartUtc = now,
            PlannedEndUtc = now.AddMinutes(minutes),
            AmountUzs = paidUzs,
            Note = CleanNote(note),
            ShiftId = (await ShiftHelper.GetOrOpenAsync(_db)).Id,
        };
        session.Segments.Add(new SessionSegment { PcId = pc.Id, PricePerHourUzs = tariff.PricePerHourUzs, StartUtc = now });
        _db.Sessions.Add(session);
        pc.State = PcState.PrepaySession;

        // The session row and its audit event must land together: if logging the event failed
        // after the session/PC-state save already committed, a real billing change would exist
        // with no corresponding event-log record. One transaction, two SaveChanges calls (the
        // first is needed so the just-added session gets a real Id to log before the second).
        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _db.SaveChangesAsync();
            LogEvent(EventType.SessionStarted, pc.Id, session.Id, WithNote($"Prepay session started: {minutes} min, {paidUzs} UZS", session.Note));
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await SendCommandAsync(pc, new ClientCommand
        {
            Type = CommandType.StartSession,
            Session = new SessionInfo { Type = SessionType.Prepay, RemainingSeconds = minutes * 60 }
        });
    }

    // ---- postpay ----

    public async Task StartPostpayAsync(Guid machineGuid, string? note = null)
    {
        var pc = await GetReadyPcAsync(machineGuid);
        var tariff = await GetTariffAsync(pc.TariffId!.Value);
        var now = DateTime.UtcNow;

        var session = new Session
        {
            PcId = pc.Id,
            Type = SessionType.Postpay,
            StartUtc = now,
            Note = CleanNote(note),
            ShiftId = (await ShiftHelper.GetOrOpenAsync(_db)).Id,
        };
        session.Segments.Add(new SessionSegment { PcId = pc.Id, PricePerHourUzs = tariff.PricePerHourUzs, StartUtc = now });
        _db.Sessions.Add(session);
        pc.State = PcState.PostpaySession;

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _db.SaveChangesAsync();
            LogEvent(EventType.SessionStarted, pc.Id, session.Id, WithNote("Postpay session started", session.Note));
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await SendCommandAsync(pc, new ClientCommand
        {
            Type = CommandType.StartSession,
            Session = new SessionInfo
            {
                Type = SessionType.Postpay,
                ElapsedSeconds = 0,
                CurrentCostUzs = tariff.MinPaymentUzs,
                MaxPaymentUzs = tariff.MaxPaymentUzs
            }
        });
    }

    /// <summary>
    /// The one "Stop"/"Paid" action for any active session: prepay is recorded as only the time really
    /// used (the unused money is handed back), postpay's final cost is computed now, free stays at 0.
    /// <paramref name="atUtc"/> is the moment the admin's window computed the amount it showed: pass it so
    /// the recorded amount is exactly what was shown and collected, even if the admin clicked a bit later.
    /// Null means "now" (the session ends at this moment).
    /// </summary>
    public async Task EndSessionEarlyAsync(Guid machineGuid, DateTime? atUtc = null)
    {
        var pc = await GetPcAsync(machineGuid);
        if (pc.State is not (PcState.PrepaySession or PcState.PostpaySession or PcState.LimitReached))
            throw new InvalidOperationException("PC has no active session to end.");

        var session = await GetActiveSessionAsync(pc.Id)
            ?? throw new InvalidOperationException("No active session found.");

        var now = EndMoment(session, atUtc);

        if (session.Type == SessionType.Postpay)
        {
            var tariff = await GetTariffAsync(pc.TariffId!.Value);
            var elapsedPerSegment = session.Segments
                .Select(seg => (ElapsedSeconds: (int)((seg.EndUtc ?? now) - seg.StartUtc).TotalSeconds, seg.PricePerHourUzs))
                .ToList();
            session.AmountUzs = Math.Min(
                Math.Max(BillingCalculator.SumPostpaySegments(elapsedPerSegment), tariff.MinPaymentUzs),
                tariff.MaxPaymentUzs);
        }
        // Free: AmountUzs stays 0.

        var reason = pc.State == PcState.LimitReached ? "Admin confirmed payment" : "Admin stopped the session";

        if (session.Type == SessionType.Prepay && session.PlannedEndUtc.HasValue
            && session.Segments.FirstOrDefault(s => s.EndUtc == null) is { } openSegment)
        {
            // Stopped early: only the time used is income, the rest is handed back (SPEC 5). Same
            // remaining-money figure the stop window shows, so the admin refunds exactly what is recorded.
            var remainingSeconds = Math.Max(0, (int)(session.PlannedEndUtc.Value - now).TotalSeconds);
            var paid = session.AmountUzs;
            session.AmountUzs = BillingCalculator.PrepayIncomeOnEarlyStop(remainingSeconds, openSegment.PricePerHourUzs, paid);
            if (paid > session.AmountUzs)
                reason += $", {paid - session.AmountUzs} UZS refunded";
        }

        // The admin collected the bill, unpaid bar products on it included: they are paid now.
        await BarService.SettleSessionSalesAsync(_db, session.Id);

        await CloseSessionAsync(session, now, reason);
    }

    /// <summary>
    /// The moment a session ends: the one the admin's window showed (<paramref name="shownAtUtc"/>), or now.
    /// Never in the future, and never before the session's latest segment began (a PC move while the
    /// window was open), so no segment gets a negative length.
    /// </summary>
    private static DateTime EndMoment(Session session, DateTime? shownAtUtc)
    {
        var now = DateTime.UtcNow;
        if (shownAtUtc is null)
            return now;

        var moment = shownAtUtc.Value < now ? shownAtUtc.Value : now;
        var latestStart = session.Segments.Select(s => s.StartUtc).DefaultIfEmpty(moment).Max();
        return moment < latestStart ? latestStart : moment;
    }

    // ---- staff unlock (Ctrl+Shift+F12 on the PC) ----

    /// <summary>
    /// Staff opened this PC with the unlock password: it is marked as being in repair (state
    /// ManualUnlocked, shown as "Repair" with 0 UZS) so the admin can see it. Only a PC with no session
    /// changes: one that is locked at its cost limit still has a session waiting to be paid, which must
    /// stay visible. The mark ends when staff press the hotkey again (<see cref="EndManualUnlockAsync"/>), when a session is
    /// started, or when the PC reconnects and is locked again.
    /// </summary>
    public async Task<bool> MarkManualUnlockAsync(Guid machineGuid)
    {
        // One database statement, like below: a session the admin starts at the same moment must win.
        return await _db.Pcs
            .Where(p => p.MachineGuid == machineGuid && (p.State == PcState.Locked || p.State == PcState.Free))
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.State, PcState.ManualUnlocked)) > 0;
    }

    /// <summary>
    /// Staff closed the repair on the PC itself (Ctrl+Shift+F12 again) and it is locked now: the card goes from Repair to Locked.
    /// Any other state is left alone, so this can never end or hide a session. Done as one database statement, because the
    /// admin may be starting a session on this PC at the same moment, and that session must win.
    /// </summary>
    public async Task<bool> EndManualUnlockAsync(Guid machineGuid) =>
        await _db.Pcs
            .Where(p => p.MachineGuid == machineGuid && p.State == PcState.ManualUnlocked)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.State, PcState.Locked)) > 0;

    // ---- items bought during a session ----

    /// <summary>
    /// One thing the client bought, as shown in the add-item and stop dialogs. <paramref name="IsUnpaid"/> marks a bar
    /// product that was sold on credit: it is on the bill, paid when the session is stopped, and shown in red.
    /// </summary>
    public record ExtraLine(int Id, string Description, int AmountUzs, bool IsUnpaid = false);

    /// <summary>
    /// Adds something the client bought to the PC's running session (any time before it is stopped).
    /// It is paid on top of the time charge when the session ends and does not affect the tariff's
    /// minimum, maximum or the prepaid time.
    /// </summary>
    public async Task AddExtraAsync(Guid machineGuid, string description, int amountUzs)
    {
        description = description?.Trim() ?? "";
        if (description == "")
            throw new InvalidOperationException("Enter the item name.");
        if (amountUzs <= 0 || amountUzs > MaxExtraUzs)
            throw new InvalidOperationException($"The price must be between 1 and {MaxExtraUzs} UZS.");

        var (pc, session) = await RequireRunningSessionAsync(machineGuid);

        _db.SessionExtras.Add(new SessionExtra { SessionId = session.Id, Description = description, AmountUzs = amountUzs });
        LogEvent(EventType.ItemAdded, pc.Id, session.Id, $"Item added: {description}, {amountUzs} UZS");
        await _db.SaveChangesAsync(); // the item and its event log entry are saved together
    }

    /// <summary>The PC and its running session, or an error when there is none. Used to add items, including bar sales.</summary>
    public async Task<(Pc Pc, Session Session)> RequireRunningSessionAsync(Guid machineGuid)
    {
        var pc = await GetPcAsync(machineGuid);
        var session = await GetActiveSessionAsync(pc.Id)
            ?? throw new InvalidOperationException("Items can only be added to a running session.");
        return (pc, session);
    }

    /// <summary>
    /// Removes an item added by mistake. Only while its session is still running - after that it is part of the bill.
    /// An item that came from a bar sale cancels that sale too.
    /// </summary>
    public async Task RemoveExtraAsync(int extraId)
    {
        var extra = await _db.SessionExtras.Include(x => x.Session).FirstOrDefaultAsync(x => x.Id == extraId)
            ?? throw new InvalidOperationException("That item no longer exists.");
        if (extra.Session!.Status != SessionStatus.Active)
            throw new InvalidOperationException("The session has already ended.");

        await using var transaction = await _db.Database.BeginTransactionAsync();

        var barSale = await _db.BarSales.FirstOrDefaultAsync(b => b.SessionExtraId == extraId && b.VoidedUtc == null);
        if (barSale is not null)
            BarService.CancelSale(_db, barSale);

        _db.SessionExtras.Remove(extra);
        LogEvent(EventType.ItemAdded, extra.Session.PcId, extra.SessionId, $"Item removed: {extra.Description}, {extra.AmountUzs} UZS");
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task<List<ExtraLine>> GetExtrasAsync(Guid machineGuid)
    {
        var pc = await GetPcAsync(machineGuid);
        var session = await GetActiveSessionAsync(pc.Id);
        if (session is null)
            return new List<ExtraLine>();

        // Which items came from an unpaid bar sale (one small query; a session has a handful of items).
        var extraIds = session.Extras.Select(x => (int?)x.Id).ToList();
        var unpaidIds = (await _db.BarSales.AsNoTracking()
                .Where(b => b.IsUnpaid && b.VoidedUtc == null && extraIds.Contains(b.SessionExtraId))
                .Select(b => b.SessionExtraId)
                .ToListAsync())
            .ToHashSet();

        return session.Extras.OrderBy(x => x.Id)
            .Select(x => new ExtraLine(x.Id, x.Description, x.AmountUzs, unpaidIds.Contains(x.Id)))
            .ToList();
    }

    /// <summary>The most one item (or one bar sale) can cost, in UZS.</summary>
    public const int MaxExtraUzs = 100_000_000;

    // ---- move ----

    public async Task MoveSessionAsync(Guid fromMachineGuid, Guid toMachineGuid)
    {
        var fromPc = await GetPcAsync(fromMachineGuid);
        if (fromPc.State is not (PcState.PrepaySession or PcState.PostpaySession))
            throw new InvalidOperationException("Source PC has no active session to move.");

        var toPc = await GetPcAsync(toMachineGuid);
        if (toPc.Id == fromPc.Id)
            throw new InvalidOperationException("Cannot move a session to the same PC.");
        if (!toPc.IsConfigured || !toPc.Enabled)
            throw new InvalidOperationException("Target PC is not available.");
        if (toPc.State is not (PcState.Free or PcState.Locked))
            throw new InvalidOperationException("Target PC is not free.");
        RequireSameTariff(fromPc, toPc);

        var session = await GetActiveSessionAsync(fromPc.Id)
            ?? throw new InvalidOperationException("No active session found on the source PC.");

        var now = DateTime.UtcNow;
        var sessionState = StateFor(session);
        ReassignSession(session, toPc, now);

        fromPc.State = PcState.Locked;
        toPc.State = sessionState;

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _db.SaveChangesAsync();
            LogEvent(EventType.SessionMoved, toPc.Id, session.Id, $"Moved from PC #{fromPc.Number} to PC #{toPc.Number}");
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await SendCommandAsync(fromPc, new ClientCommand { Type = CommandType.EndSession });
        await SendCommandAsync(fromPc, new ClientCommand { Type = CommandType.Lock, Lock = await BuildLockInfoAsync(fromPc, limitReached: false) });

        var sessionInfo = await BuildSessionInfoAsync(toPc, session);
        await SendCommandAsync(toPc, new ClientCommand { Type = CommandType.StartSession, Session = sessionInfo });
    }

    /// <summary>
    /// Both PCs are in a running session: the two sessions trade places. Same tariff only, so
    /// neither session's price changes and no time or money needs recalculating.
    /// </summary>
    public async Task SwapSessionsAsync(Guid firstMachineGuid, Guid secondMachineGuid)
    {
        var firstPc = await GetPcAsync(firstMachineGuid);
        var secondPc = await GetPcAsync(secondMachineGuid);
        if (firstPc.Id == secondPc.Id)
            throw new InvalidOperationException("Cannot swap a PC with itself.");

        foreach (var pc in new[] { firstPc, secondPc })
        {
            if (pc.State is not (PcState.PrepaySession or PcState.PostpaySession))
                throw new InvalidOperationException($"PC #{pc.Number} has no running session to swap.");
        }
        RequireSameTariff(firstPc, secondPc);

        var firstSession = await GetActiveSessionAsync(firstPc.Id)
            ?? throw new InvalidOperationException($"No active session found on PC #{firstPc.Number}.");
        var secondSession = await GetActiveSessionAsync(secondPc.Id)
            ?? throw new InvalidOperationException($"No active session found on PC #{secondPc.Number}.");

        var now = DateTime.UtcNow;
        var firstState = StateFor(firstSession);
        var secondState = StateFor(secondSession);

        ReassignSession(firstSession, secondPc, now);
        ReassignSession(secondSession, firstPc, now);
        firstPc.State = secondState;
        secondPc.State = firstState;

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _db.SaveChangesAsync();
            LogEvent(EventType.SessionMoved, secondPc.Id, firstSession.Id, $"Swapped: moved from PC #{firstPc.Number} to PC #{secondPc.Number}");
            LogEvent(EventType.SessionMoved, firstPc.Id, secondSession.Id, $"Swapped: moved from PC #{secondPc.Number} to PC #{firstPc.Number}");
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        // StartSession on a PC that is already in a session simply replaces what its timer shows.
        await SendCommandAsync(secondPc, new ClientCommand { Type = CommandType.StartSession, Session = await BuildSessionInfoAsync(secondPc, firstSession) });
        await SendCommandAsync(firstPc, new ClientCommand { Type = CommandType.StartSession, Session = await BuildSessionInfoAsync(firstPc, secondSession) });
    }

    /// <summary>A session only moves between resources of the same kind on the same tariff (a named resource never goes to a PC).</summary>
    private static void RequireSameTariff(Pc a, Pc b)
    {
        if (a.Kind != b.Kind || !a.TariffId.HasValue || a.TariffId != b.TariffId)
            throw new InvalidOperationException("A session can only be moved between resources of the same kind and tariff.");
    }

    private static PcState StateFor(Session session) =>
        session.Type == SessionType.Prepay ? PcState.PrepaySession : PcState.PostpaySession;

    /// <summary>Closes the session's current segment and opens a new one, at the same price, on <paramref name="toPc"/>.</summary>
    private static void ReassignSession(Session session, Pc toPc, DateTime now)
    {
        var oldSegment = session.Segments.First(s => s.EndUtc == null);
        oldSegment.EndUtc = now;
        session.Segments.Add(new SessionSegment { PcId = toPc.Id, PricePerHourUzs = oldSegment.PricePerHourUzs, StartUtc = now });
        session.PcId = toPc.Id;
    }

    // ---- background ticks (called by SessionMonitorService) and startup restore ----

    /// <summary>Power-cut restore (SPEC 5): closes prepay sessions whose planned end passed while the server was down.</summary>
    public Task RestoreActiveSessionsAsync() => EndExpiredPrepaySessionsAsync();

    public async Task EndExpiredPrepaySessionsAsync()
    {
        var now = DateTime.UtcNow;

        // Only the sessions whose time is up are read (usually none): this runs every 2 seconds.
        var expiring = await _db.Sessions
            .Include(s => s.Segments)
            .Where(s => s.Status == SessionStatus.Active && s.Type == SessionType.Prepay && s.PlannedEndUtc != null && s.PlannedEndUtc <= now)
            .ToListAsync();

        foreach (var session in expiring)
        {
            // One session failing (a busy database, a client that cannot be reached) must not stop the others from ending.
            try
            {
                if (BillingCalculator.IsPrepayExpired(session.PlannedEndUtc!.Value, now) && await StillActiveOnSamePcAsync(session))
                {
                    await KeepUnpaidItemsAsync(session);
                    await CloseSessionAsync(session, session.PlannedEndUtc.Value, "Prepay session time ran out");
                }
            }
            catch (Exception ex)
            {
                ServerLog.Error($"EndExpiredPrepaySessions (session {session.Id})", ex);
            }
        }
    }

    /// <summary>
    /// A session that runs out by itself has no Stop window, so nobody has collected the money for what the player bought on top of
    /// the time. Bar items leave the bill and are ordinary debts from now on: the Unpaid list has them, and they can be paid or
    /// cancelled there. Items typed in by hand are in no list, so the log says what is still to be collected.
    /// Does not save; <see cref="CloseSessionAsync"/> saves it together with the end of the session.
    /// </summary>
    private async Task KeepUnpaidItemsAsync(Session session)
    {
        var items = await _db.SessionExtras.Where(x => x.SessionId == session.Id).ToListAsync();
        if (items.Count == 0)
            return;

        foreach (var sale in await _db.BarSales.Where(s => s.SessionId == session.Id && s.SessionExtraId != null).ToListAsync())
        {
            var item = items.First(x => x.Id == sale.SessionExtraId);
            sale.SessionExtraId = null;
            sale.SessionExtra = null;
            _db.SessionExtras.Remove(item);
            items.Remove(item);
        }

        if (items.Count > 0)
            LogEvent(EventType.Warning, session.PcId, session.Id,
                $"Time ran out, items still to be paid: {items.Sum(x => x.AmountUzs)} UZS ({string.Join(", ", items.Select(x => x.Description))})");
    }

    /// <summary>
    /// Raises every running postpay session's cost, locks the PC at the tariff maximum, and tells the client the
    /// cost now. <paramref name="shouldSendUpdate"/> (session id, now) lets the caller send that update less often
    /// than the ticks (see <see cref="PostpayUpdateThrottle"/>); null sends it every time.
    /// </summary>
    public async Task TickPostpayCostsAsync(Func<int, DateTime, bool>? shouldSendUpdate = null)
    {
        var now = DateTime.UtcNow;
        var sessions = await _db.Sessions
            .Include(s => s.Segments)
            .Include(s => s.Pc)
            .Where(s => s.Status == SessionStatus.Active && s.Type == SessionType.Postpay)
            .ToListAsync();

        var tariffs = sessions.Count > 0 ? await LoadTariffsAsync() : new Dictionary<int, Tariff>();
        foreach (var session in sessions)
        {
            try
            {
                var pc = session.Pc;
                if (pc is null || pc.State == PcState.LimitReached || !pc.TariffId.HasValue)
                    continue;

                var openSegment = session.Segments.FirstOrDefault(s => s.EndUtc == null);
                if (openSegment is null)
                    continue;

                var tariff = tariffs.GetValueOrDefault(pc.TariffId.Value);
                if (tariff is null ||!BillingCalculator.IsValidTariff(tariff.PricePerHourUzs, tariff.MinPaymentUzs, tariff.MaxPaymentUzs))
                    continue; // misconfigured tariff: freeze this one session's cost rather than mis-bill it or crash the tick for every other PC

                var elapsedPerSegment = session.Segments
                    .Select(seg => (ElapsedSeconds: (int)((seg.EndUtc ?? now) - seg.StartUtc).TotalSeconds, seg.PricePerHourUzs))
                    .ToList();
                var totalElapsed = elapsedPerSegment.Sum(s => s.ElapsedSeconds);
                var cost = Math.Max(BillingCalculator.SumPostpaySegments(elapsedPerSegment), tariff.MinPaymentUzs);

                if (BillingCalculator.HasReachedLimit(cost, tariff.MaxPaymentUzs))
                {
                    // The admin may have paid or moved this session since the list above was read: look again before locking.
                    if (!await StillActiveOnSamePcAsync(session))
                        continue;
                    await _db.Entry(pc).ReloadAsync();
                    if (pc.State != PcState.PostpaySession)
                        continue;

                    openSegment.EndUtc = now; // frozen - no more time counts once locked, waiting for the admin
                    pc.State = PcState.LimitReached;

                    await using (var transaction = await _db.Database.BeginTransactionAsync())
                    {
                        await _db.SaveChangesAsync();
                        LogEvent(EventType.LimitReached, pc.Id, session.Id, $"PC #{pc.Number} reached the tariff maximum");
                        await _db.SaveChangesAsync();
                        await transaction.CommitAsync();
                    }

                    await SendCommandAsync(pc, new ClientCommand { Type = CommandType.Lock, Lock = await BuildLockInfoAsync(pc, limitReached: true) });
                }
                else if (shouldSendUpdate is null || shouldSendUpdate(session.Id, now))
                {
                    await SendCommandAsync(pc, new ClientCommand
                    {
                        Type = CommandType.UpdateSession,
                        Session = BuildPostpayInfo(session, now, totalElapsed, cost, tariff)
                    });
                }
            }
            catch (Exception ex)
            {
                // One PC failing (busy database, unreachable client) must not stop the cost tick for every other PC.
                ServerLog.Error($"TickPostpayCosts (session {session.Id})", ex);
            }
        }
    }

    /// <summary>
    /// What a PC should be doing right now, used to resync a client the moment it reconnects
    /// (SPEC 4 "Offline rule" and SPEC 5 "Power cuts / restarts").
    /// </summary>
    public async Task<ClientCommand?> BuildCurrentCommandAsync(Pc pc)
    {
        if (!pc.IsConfigured)
            return null;

        // It went offline and came back (or was rebooted): the client locks itself again, so the repair is over.
        if (pc.State == PcState.ManualUnlocked)
        {
            pc.State = PcState.Locked;
            await _db.SaveChangesAsync();
        }

        switch (pc.State)
        {
            case PcState.Free:
                return new ClientCommand { Type = CommandType.Unlock };

            case PcState.Locked:
                return new ClientCommand { Type = CommandType.Lock, Lock = await BuildLockInfoAsync(pc, limitReached: false) };

            case PcState.LimitReached:
                return new ClientCommand { Type = CommandType.Lock, Lock = await BuildLockInfoAsync(pc, limitReached: true) };

            case PcState.PrepaySession:
            case PcState.PostpaySession:
                var session = await GetActiveSessionAsync(pc.Id);
                return session is null
                    ? new ClientCommand { Type = CommandType.Lock, Lock = await BuildLockInfoAsync(pc, limitReached: false) }
                    : new ClientCommand { Type = CommandType.UpdateSession, Session = await BuildSessionInfoAsync(pc, session) };

            default:
                return null;
        }
    }

    // ---- read-only queries for the admin panel (Phase 4) ----

    /// <summary>
    /// One row's worth of session info for the main table: amount is "paid" for prepay, "current
    /// cost" otherwise. ConsumedUzs/CapUzs let the UI show progress toward a ceiling (money spent
    /// so far vs. the prepaid total, or current postpay cost vs. the tariff max) - CapUzs is 0 for
    /// free sessions, which have no such ceiling to show. RemainingMoneyUzs is the unused part of a
    /// prepay payment (0 for other sessions) - shown when the admin stops a prepay session early.
    /// </summary>
    public record ActiveSessionSnapshot(int SessionId, SessionType Type, DateTime StartUtc, DateTime? PlannedEndUtc,
        int AmountOrCostUzs, int RemainingSeconds, bool IsFree, int ConsumedUzs, int CapUzs, int RemainingMoneyUzs = 0, string? Note = null, int ExtrasUzs = 0, DateTime AtUtc = default);

    public async Task<Dictionary<int, ActiveSessionSnapshot>> GetActiveSessionSnapshotsAsync()
    {
        // Read only (nothing here is changed or saved), so nothing needs tracking.
        var sessions = await _db.Sessions.AsNoTracking()
            .Include(s => s.Segments)
            .Include(s => s.Extras)
            .Include(s => s.Pc)
            .Where(s => s.Status == SessionStatus.Active)
            .ToListAsync();

        var tariffs = await LoadTariffsAsync();
        var result = new Dictionary<int, ActiveSessionSnapshot>();
        foreach (var session in sessions)
        {
            if (session.Pc is null)
                continue;

            result[session.PcId] = await BuildSnapshotAsync(session.Pc, session, tariffs);
        }

        return result;
    }

    public async Task<ActiveSessionSnapshot?> GetActiveSessionSnapshotAsync(Guid machineGuid)
    {
        var pc = await GetPcAsync(machineGuid);
        var session = await GetActiveSessionAsync(pc.Id);
        return session is null ? null : await BuildSnapshotAsync(pc, session, atUtc: DateTime.UtcNow);
    }

    /// <param name="atUtc">The moment every number in the snapshot is computed for (null = now). The snapshot keeps it in
    /// <see cref="ActiveSessionSnapshot.AtUtc"/>, so a window can later end the session at that same moment.</param>
    private async Task<ActiveSessionSnapshot> BuildSnapshotAsync(Pc pc, Session session, Dictionary<int, Tariff>? tariffs = null, DateTime? atUtc = null)
    {
        var at = atUtc ?? DateTime.UtcNow;
        var info = await BuildSessionInfoAsync(pc, session, tariffs, at);
        var amountOrCost = session.Type == SessionType.Prepay ? session.AmountUzs : info.CurrentCostUzs;

        int consumedUzs;
        int capUzs;
        var remainingMoneyUzs = 0;

        if (session.Type == SessionType.Prepay && session.PlannedEndUtc.HasValue)
        {
            // Valued at the price of the PC the session is on right now (after a move, that is the new PC's price).
            var openSegment = session.Segments.FirstOrDefault(s => s.EndUtc == null);
            if (openSegment is not null)
                remainingMoneyUzs = BillingCalculator.RemainingPrepayMoney(info.RemainingSeconds, openSegment.PricePerHourUzs, session.AmountUzs);

            // Pure progress indicator (not a billing calculation) - how much of the prepaid time/
            // money has elapsed so far, proportional to the planned total.
            var totalPlannedSeconds = (session.PlannedEndUtc.Value - session.StartUtc).TotalSeconds;
            var elapsedSeconds = totalPlannedSeconds - info.RemainingSeconds;
            var fraction = totalPlannedSeconds > 0 ? Math.Clamp(elapsedSeconds / totalPlannedSeconds, 0, 1) : 0;
            capUzs = session.AmountUzs;
            consumedUzs = (int)Math.Round(capUzs * fraction);
        }
        else if (session.Type == SessionType.Postpay)
        {
            var tariff = tariffs is null
                ? await GetTariffAsync(pc.TariffId!.Value)
                : RequireValidTariff(tariffs.GetValueOrDefault(pc.TariffId!.Value));
            capUzs = tariff.MaxPaymentUzs;
            consumedUzs = info.CurrentCostUzs;
        }
        else
        {
            capUzs = 0;
            consumedUzs = 0;
        }

        return new ActiveSessionSnapshot(session.Id, session.Type, session.StartUtc, session.PlannedEndUtc,
            amountOrCost, info.RemainingSeconds, session.IsFree, consumedUzs, capUzs, remainingMoneyUzs, session.Note, session.Extras.Sum(x => x.AmountUzs), at);
    }

    /// <summary>
    /// The ApplySettings command carrying the current General settings and this PC's own ones; sent on connect and whenever
    /// settings are saved.
    /// </summary>
    public async Task<ClientCommand> BuildApplySettingsCommandAsync(Pc pc)
    {
        var setting = await SettingsHelper.GetOrCreateAsync(_db);
        return new ClientCommand
        {
            Type = CommandType.ApplySettings,
            Settings = new ClientSettingsDto
            {
                ClubName = setting.ClubName,
                LockScreenText = setting.LockScreenText,
                LockScreenLanguage = setting.LockScreenLanguage,
                WarningMinutes1 = setting.WarningMinutes1,
                WarningMinutes2 = setting.WarningMinutes2,
                AfterSessionAction = setting.AfterSessionAction,
                ProcessListCsv = setting.ProcessListCsv,
                UnlockPasswordHash = setting.ClientUnlockPasswordHash,
                AutoShutdownAfterMinutes = setting.AutoShutdownAfterMinutes,
                // Not told to a PC that is not set up (yet, or any more): its row starts without the tick, which must not take the
                // game screen away from a PC that has it.
                GameScreen = pc.IsConfigured ? pc.GameScreen : null,
                BlockedProgramsCsv = setting.BlockedProgramsCsv,
                // The launcher is gone, but a PC that had it on when it was removed waits for this word to let go of it.
                LauncherMode = false
            }
        };
    }

    /// <summary>Pushes the current General settings to every online, configured PC (SPEC section 8).</summary>
    public async Task BroadcastSettingsAsync()
    {
        // Not tracked: Settings has all PCs loaded since it was opened, and one that came online since then would be left out.
        var onlinePcs = await _db.Pcs.AsNoTracking().Where(p => p.IsOnline && p.Number != null).ToListAsync();
        foreach (var pc in onlinePcs)
            await SendCommandAsync(pc, await BuildApplySettingsCommandAsync(pc));
    }

    /// <summary>
    /// Mints this PC's permanent auth token (ClubHub.Heartbeat) the moment the admin finishes
    /// configuring it in Settings > Computers & Other, binding the token to whichever
    /// connection is registered for this exact MachineGuid *right now* - never to "whoever
    /// heartbeats next", which would let anyone who already knows or guessed the GUID (e.g. from
    /// an earlier heartbeat sniffed on the LAN) race the real PC for its own token at any point
    /// after being configured, with no further verification. Tying it to the admin's own Save
    /// action means the only way to win that race is to already be actively impersonating this
    /// PC's connection at the exact moment the admin clicks Save - which collides with and
    /// disrupts the real PC's own connection, unlike silently sniffing a GUID and waiting.
    /// Does nothing if this PC is not currently connected (not yet provisioned, or IsManual and
    /// never connects at all) - call this again after Settings is saved once it is online, e.g.
    /// simply by opening Settings and saving again for any reason.
    /// </summary>
    public async Task ProvisionPcIfNeededAsync(Pc pc)
    {
        if (!pc.IsConfigured || pc.AuthTokenHash is not null)
            return;

        if (!ClubHub.TryGetConnectionId(pc.MachineGuid, out var connectionId))
            return;

        var token = PcTokenHasher.GenerateToken();
        pc.AuthTokenHash = PcTokenHasher.Hash(token);
        await _db.SaveChangesAsync();

        await _hub.Clients.Client(connectionId).SendAsync(HubMethodNames.ReceiveCommand,
            new ClientCommand { Type = CommandType.ProvisionToken, AuthToken = token });
    }

    // ---- shared helpers ----

    /// <summary>The optional note typed when starting a session: trimmed, and null when left empty.</summary>
    private static string? CleanNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static string WithNote(string message, string? note) => note is null ? message : $"{message} - {note}";

    private async Task<Pc> GetPcAsync(Guid machineGuid) =>
        await _db.Pcs.FirstOrDefaultAsync(p => p.MachineGuid == machineGuid)
            ?? throw new InvalidOperationException("Unknown PC.");

    private async Task<Pc> GetReadyPcAsync(Guid machineGuid)
    {
        var pc = await GetPcAsync(machineGuid);
        if (!pc.IsConfigured)
            throw new InvalidOperationException("PC is not configured yet (no number/class assigned).");
        if (!pc.Enabled)
            throw new InvalidOperationException("PC is disabled.");
        if (pc.State is PcState.PrepaySession or PcState.PostpaySession or PcState.LimitReached)
            throw new InvalidOperationException("PC already has an active session.");
        return pc;
    }

    private async Task<Tariff> GetTariffAsync(int tariffId) =>
        RequireValidTariff(await TariffsHelper.GetAsync(_db, tariffId));

    private static Tariff RequireValidTariff(Tariff? tariff)
    {
        if (tariff is null)
            throw new InvalidOperationException("That tariff no longer exists.");

        if (!BillingCalculator.IsValidTariff(tariff.PricePerHourUzs, tariff.MinPaymentUzs, tariff.MaxPaymentUzs))
            throw new InvalidOperationException(
                $"Tariff \"{tariff.Name}\" has no valid price/min/max configured and cannot be used to bill a session yet.");

        return tariff;
    }

    /// <summary>All tariffs at once, for work that goes through many sessions (one query instead of one per session).</summary>
    private async Task<Dictionary<int, Tariff>> LoadTariffsAsync() =>
        (await _db.Tariffs.AsNoTracking().ToListAsync()).ToDictionary(t => t.Id);

    private Task<Session?> GetActiveSessionAsync(int pcId) =>
        _db.Sessions.Include(s => s.Segments).Include(s => s.Extras)
            .Where(s => s.PcId == pcId && s.Status == SessionStatus.Active)
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync();

    private async Task<LockInfo> BuildLockInfoAsync(Pc pc, bool limitReached)
    {
        Tariff? tariff = pc.TariffId.HasValue ? await TariffsHelper.GetAsync(_db, pc.TariffId.Value) : null;

        return new LockInfo
        {
            LimitReached = limitReached,
            PcNumber = pc.Number,
            TariffName = tariff?.Name,
            PricePerHourUzs = tariff?.PricePerHourUzs ?? 0
        };
    }

    private async Task<SessionInfo> BuildSessionInfoAsync(Pc pc, Session session, Dictionary<int, Tariff>? tariffs = null, DateTime? atUtc = null)
    {
        var now = atUtc ?? DateTime.UtcNow;

        if (session.Type == SessionType.Prepay)
        {
            var remaining = Math.Max(0, (int)(session.PlannedEndUtc!.Value - now).TotalSeconds);
            return new SessionInfo { Type = SessionType.Prepay, RemainingSeconds = remaining };
        }

        var elapsedPerSegment = session.Segments
            .Select(seg => (ElapsedSeconds: (int)((seg.EndUtc ?? now) - seg.StartUtc).TotalSeconds, seg.PricePerHourUzs))
            .ToList();
        var totalElapsed = elapsedPerSegment.Sum(s => s.ElapsedSeconds);

        if (session.Type == SessionType.Free)
            return new SessionInfo { Type = SessionType.Free, ElapsedSeconds = totalElapsed, CurrentCostUzs = 0, MaxPaymentUzs = 0 };

        var tariff = tariffs is null
            ? await GetTariffAsync(pc.TariffId!.Value)
            : RequireValidTariff(tariffs.GetValueOrDefault(pc.TariffId!.Value));
        var cost = Math.Min(
            Math.Max(BillingCalculator.SumPostpaySegments(elapsedPerSegment), tariff.MinPaymentUzs),
            tariff.MaxPaymentUzs);
        return BuildPostpayInfo(session, now, totalElapsed, cost, tariff);
    }

    /// <summary>The postpay SessionInfo, including the pieces the client needs to keep the cost growing on its own.</summary>
    private static SessionInfo BuildPostpayInfo(Session session, DateTime now, int totalElapsed, int cost, Tariff tariff)
    {
        var openSegment = session.Segments.FirstOrDefault(s => s.EndUtc == null);
        var closedSegmentsCost = BillingCalculator.SumPostpaySegments(session.Segments
            .Where(s => s.EndUtc != null)
            .Select(s => ((int)(s.EndUtc!.Value - s.StartUtc).TotalSeconds, s.PricePerHourUzs)));

        return new SessionInfo
        {
            Type = SessionType.Postpay,
            ElapsedSeconds = totalElapsed,
            CurrentCostUzs = cost,
            MaxPaymentUzs = tariff.MaxPaymentUzs,
            ClosedSegmentsCostUzs = closedSegmentsCost,
            OpenSegmentElapsedSeconds = openSegment is null ? 0 : (int)(now - openSegment.StartUtc).TotalSeconds,
            PricePerHourUzs = openSegment?.PricePerHourUzs ?? 0,
            MinPaymentUzs = tariff.MinPaymentUzs
        };
    }

    /// <summary>
    /// The ticks read their sessions, then change them a moment later, while an admin action (Paid, Stop, Move) can happen in
    /// between on another DbContext. Reads the session row again; false means it has ended or moved to another PC since,
    /// so the tick must leave it alone (the next tick sees the new situation with fresh data).
    /// </summary>
    private async Task<bool> StillActiveOnSamePcAsync(Session session)
    {
        var pcId = session.PcId;
        await _db.Entry(session).ReloadAsync();
        return session.Status == SessionStatus.Active && session.PcId == pcId;
    }

    private async Task CloseSessionAsync(Session session, DateTime endUtc, string reason)
    {
        var pc = await _db.Pcs.FindAsync(session.PcId) ?? throw new InvalidOperationException("PC not found.");

        var openSegment = session.Segments.FirstOrDefault(s => s.EndUtc == null);
        if (openSegment is not null)
            openSegment.EndUtc = endUtc;

        session.ActualEndUtc = endUtc;
        session.Status = SessionStatus.Ended;
        pc.State = PcState.Locked;

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _db.SaveChangesAsync();
            LogEvent(EventType.SessionEnded, pc.Id, session.Id, $"{reason} ({session.AmountUzs} UZS)");
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await SendCommandAsync(pc, new ClientCommand { Type = CommandType.EndSession });
        await SendCommandAsync(pc, new ClientCommand { Type = CommandType.Lock, Lock = await BuildLockInfoAsync(pc, limitReached: false) });
    }

    private void LogEvent(EventType type, int? pcId, int? sessionId, string message) =>
        _db.EventLogEntries.Add(new EventLogEntry { Type = type, PcId = pcId, SessionId = sessionId, Message = message });

    private async Task SendCommandAsync(Pc pc, ClientCommand command)
    {
        // Never address a command to a PC the server itself believes is offline, even if a
        // (possibly stale) connection mapping still exists - see ClubHub's connection lifecycle.
        if (!pc.IsOnline)
            return;

        if (ClubHub.TryGetConnectionId(pc.MachineGuid, out var connectionId))
            await _hub.Clients.Client(connectionId).SendAsync(HubMethodNames.ReceiveCommand, command);
    }
}
