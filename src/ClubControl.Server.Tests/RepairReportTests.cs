using ClubControl.Server.Data;
using ClubControl.Server.Services;
using ClubControl.Shared;
using ClubControl.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace ClubControl.Server.Tests;

/// <summary>What a PC reports when staff open it (Repair) and close it again with Ctrl+Shift+F12.</summary>
public class RepairReportTests : SessionTestBase
{
    private const string Token = "the-real-token";

    [Fact]
    public async Task Opening_and_closing_the_repair_changes_the_card_and_writes_two_log_lines()
    {
        await GiveTokenAsync();

        using (var db = NewDb())
            await HubFor(db).ReportManualUnlock(Pc1, Token);
        Assert.Equal(PcState.ManualUnlocked, (await GetPcAsync(Pc1)).State);

        using (var db = NewDb())
            await HubFor(db).ReportRepairEnded(Pc1, Token);

        var pc = await GetPcAsync(Pc1);
        Assert.Equal(PcState.Locked, pc.State);

        using var check = NewDb();
        Assert.Equal(1, await check.EventLogEntries.CountAsync(e => e.Type == EventType.ManualUnlock && e.PcId == pc.Id));
        var line = await check.EventLogEntries.SingleAsync(e => e.Type == EventType.RepairEnded && e.PcId == pc.Id);
        Assert.Contains("Repair closed", line.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a-guess")]
    public async Task Another_machine_cannot_close_the_repair(string? wrongToken)
    {
        await GiveTokenAsync();
        using (var db = NewDb())
            await HubFor(db).ReportManualUnlock(Pc1, Token);

        using (var db = NewDb())
            await HubFor(db).ReportRepairEnded(Pc1, wrongToken);

        Assert.Equal(PcState.ManualUnlocked, (await GetPcAsync(Pc1)).State);
        using var check = NewDb();
        Assert.Equal(0, await check.EventLogEntries.CountAsync(e => e.Type == EventType.RepairEnded));
    }

    [Fact]
    public async Task A_PC_with_a_session_cannot_end_it_with_this_report()
    {
        await GiveTokenAsync();
        using (var db = NewDb())
            await ServiceFor(db).StartPostpayAsync(Pc1);

        using (var db = NewDb())
            await HubFor(db).ReportRepairEnded(Pc1, Token);

        Assert.Equal(PcState.PostpaySession, (await GetPcAsync(Pc1)).State);
        Assert.Equal(SessionStatus.Active, (await GetOnlySessionAsync()).Status);
    }

    [Fact]
    public async Task A_repair_during_a_session_does_not_change_the_session_or_its_price()
    {
        await GiveTokenAsync();
        using (var db = NewDb())
            await ServiceFor(db).StartPostpayAsync(Pc1);
        await BackdateSessionAsync(TimeSpan.FromMinutes(90) - TimeSpan.FromSeconds(20));
        var before = await SnapshotAsync();

        using (var db = NewDb())
            await HubFor(db).ReportManualUnlock(Pc1, Token);
        Assert.Equal(PcState.PostpaySession, (await GetPcAsync(Pc1)).State);

        using (var db = NewDb())
            await HubFor(db).ReportRepairEnded(Pc1, Token);

        var after = await SnapshotAsync();
        Assert.Equal(PcState.PostpaySession, (await GetPcAsync(Pc1)).State);
        Assert.Equal(before.SessionId, after.SessionId);
        Assert.Equal(before.StartUtc, after.StartUtc);
        Assert.Equal(before.AmountOrCostUzs, after.AmountOrCostUzs);

        using var check = NewDb();
        var lines = await check.EventLogEntries.Where(e => e.Type == EventType.ManualUnlock || e.Type == EventType.RepairEnded).ToListAsync();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, line => Assert.Contains("its session goes on", line.Message));
    }

    private async Task<SessionService.ActiveSessionSnapshot> SnapshotAsync()
    {
        using var db = NewDb();
        return (await ServiceFor(db).GetActiveSessionSnapshotAsync(Pc1))!;
    }

    private async Task GiveTokenAsync()
    {
        using var db = NewDb();
        (await db.Pcs.SingleAsync(p => p.MachineGuid == Pc1)).AuthTokenHash = PcTokenHasher.Hash(Token);
        await db.SaveChangesAsync();
    }

    private static Hubs.ClubHub HubFor(ClubDbContext db) => HubFakes.Hub(db, ServiceFor(db), new HeartbeatTracker());
}
