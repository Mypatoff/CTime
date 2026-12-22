using ClubControl.Shared;

namespace ClubControl.Tests;

public class GameScreenPlanTests
{
    // A PC that works as it should: turned on, Shell value set, game screen running.
    private static readonly GameScreenFacts Working = new() { Wanted = true, ShellIsOurs = true, Running = true };

    // Just turned on: the value is written, but the normal desktop is still there.
    private static readonly GameScreenFacts WaitingForRestart = new() { Wanted = true, ShellIsOurs = true, DesktopOpen = true, IdleLocked = true };

    [Fact]
    public void A_normal_PC_is_never_touched()
    {
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(new() { Wanted = false, DesktopOpen = true, IdleLocked = true }));
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(new() { Wanted = null, DesktopOpen = true, IdleLocked = true }));
    }

    [Fact]
    public void Turning_it_on_writes_the_value_first_and_restarts_only_when_idle()
    {
        Assert.Equal(GameScreenStep.SetShell, GameScreenPlan.Decide(new() { Wanted = true, DesktopOpen = true }));
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(WaitingForRestart with { IdleLocked = false }));
        Assert.Equal(GameScreenStep.Restart, GameScreenPlan.Decide(WaitingForRestart));
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(Working with { IdleLocked = true }));
    }

    [Fact]
    public void Turning_it_off_removes_the_value_first_and_restarts_only_when_idle()
    {
        Assert.Equal(GameScreenStep.ClearShell, GameScreenPlan.Decide(Working with { Wanted = false }));

        var cleared = Working with { Wanted = false, ShellIsOurs = false };
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(cleared));
        Assert.Equal(GameScreenStep.Restart, GameScreenPlan.Decide(cleared with { IdleLocked = true }));
    }

    [Fact]
    public void Without_a_server_the_PC_stays_as_it_is_and_the_game_screen_is_still_kept_alive()
    {
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(Working with { Wanted = null }));
        Assert.Equal(GameScreenStep.StartGameScreen,
            GameScreenPlan.Decide(Working with { Wanted = null, Running = false, SecondsMissing = 10 }));
    }

    [Fact]
    public void Another_programs_shell_is_never_replaced() =>
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(new() { Wanted = true, ShellIsForeign = true, IdleLocked = true }));

    [Fact]
    public void Two_restarts_are_at_least_ten_minutes_apart()
    {
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(WaitingForRestart with { SinceLastRestart = TimeSpan.FromMinutes(9) }));
        Assert.Equal(GameScreenStep.Restart, GameScreenPlan.Decide(WaitingForRestart with { SinceLastRestart = TimeSpan.FromMinutes(10) }));
        Assert.Equal(GameScreenStep.Restart, GameScreenPlan.Decide(WaitingForRestart with { SinceLastRestart = TimeSpan.FromHours(-5) }));
    }

    [Fact]
    public void A_PC_where_Windows_ignores_the_value_gives_up_instead_of_restarting_for_ever() =>
        Assert.Equal(GameScreenStep.GiveUp, GameScreenPlan.Decide(WaitingForRestart with { RestartsWithoutSuccess = 2 }));

    [Fact]
    public void A_missing_game_screen_is_started_again_and_given_up_after_three_tries()
    {
        var gone = Working with { Running = false };

        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(gone with { SecondsMissing = 9 }));
        Assert.Equal(GameScreenStep.StartGameScreen, GameScreenPlan.Decide(gone with { SecondsMissing = 10, RecentStarts = 2 }));
        Assert.Equal(GameScreenStep.GiveUp, GameScreenPlan.Decide(gone with { SecondsMissing = 10, RecentStarts = 3 }));
    }

    [Fact]
    public void After_giving_up_the_normal_desktop_stays()
    {
        Assert.Equal(GameScreenStep.ClearShell, GameScreenPlan.Decide(Working with { GaveUp = true }));
        Assert.Equal(GameScreenStep.None,
            GameScreenPlan.Decide(new() { Wanted = true, GaveUp = true, DesktopOpen = true, IdleLocked = true }));
    }

    [Theory]
    [InlineData(CommandType.StartSession, false, true)]   // a player comes while the desktop is open from a repair
    [InlineData(CommandType.UpdateSession, false, true)]  // the same, after the PC was offline
    [InlineData(CommandType.Unlock, false, true)]
    [InlineData(CommandType.UpdateSession, true, false)]  // repair during a session: the server repeats it, the repair goes on
    [InlineData(CommandType.StartSession, true, true)]    // ... but another player's session ends the repair
    [InlineData(CommandType.Lock, true, false)]
    [InlineData(CommandType.ApplySettings, false, false)]
    public void A_player_never_gets_the_desktop_of_a_repair(CommandType command, bool repairDuringSession, bool closesFirst) =>
        Assert.Equal(closesFirst, GameScreenPlan.ClosesDesktopBefore(command, repairDuringSession));

    [Theory]
    [InlineData("totalcmd64", 1, true)]            // staff opened it and forgot it
    [InlineData("cs2", -1, false)]                 // the player's game, open since before the repair
    [InlineData("explorer", 1, false)]             // asked to close itself, never ended
    [InlineData("ClubControl.Client", 1, false)]
    public void Closing_a_repair_ends_only_what_staff_opened(string name, int startedMinutesAfterRepair, bool ends)
    {
        var repair = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(ends, GameScreenPlan.IsLeftFromRepair(name, repair.AddMinutes(startedMinutesAfterRepair), repair));
    }

    [Fact]
    public void A_session_shown_some_seconds_late_has_the_right_time()
    {
        var sent = new ClubControl.Shared.Dto.SessionInfo
        {
            Type = SessionType.Postpay, RemainingSeconds = 5, ElapsedSeconds = 100, OpenSegmentElapsedSeconds = 40, PricePerHourUzs = 12_000,
        };

        var shown = sent.After(12);

        Assert.Equal((0, 112, 52, 12_000), (shown.RemainingSeconds, shown.ElapsedSeconds, shown.OpenSegmentElapsedSeconds, shown.PricePerHourUzs));
        Assert.Equal(100, sent.ElapsedSeconds);
    }

    [Fact]
    public void Windows_is_never_pointed_at_a_program_that_is_not_installed()
    {
        Assert.Equal(GameScreenStep.None, GameScreenPlan.Decide(new() { Wanted = true, ProgramExists = false, DesktopOpen = true }));
        Assert.Equal(GameScreenStep.GiveUp, GameScreenPlan.Decide(Working with { Running = false, ProgramExists = false }));
    }

    [Theory]
    [InlineData(true, true, false, false, false, true)]   // game screen in use
    [InlineData(null, true, false, false, false, true)]   // the same with no server
    [InlineData(true, true, true, false, false, false)]   // turned on, not restarted yet
    [InlineData(true, true, false, false, true, false)]   // repair
    [InlineData(true, false, true, true, false, true)]    // gave up: normal desktop, still protected
    [InlineData(false, false, true, true, false, false)]  // turned off
    [InlineData(null, false, true, false, false, false)]  // normal PC
    public void Programs_are_blocked_only_on_a_PC_with_the_game_screen_and_never_during_repair(
        bool? wanted, bool shellIsOurs, bool desktopOpen, bool gaveUp, bool inRepair, bool expected) =>
        Assert.Equal(expected, GameScreenPlan.IsBlocking(wanted, shellIsOurs, desktopOpen, gaveUp, inRepair));

    [Fact]
    public void The_restart_count_survives_its_file_and_a_damaged_file_means_none()
    {
        var saved = new GameScreenRestarts(2, new DateTime(2026, 12, 23, 10, 30, 0, DateTimeKind.Utc));

        Assert.Equal(saved, GameScreenRestarts.Parse(saved.Format()));
        Assert.Null(GameScreenRestarts.Parse(null));
        Assert.Null(GameScreenRestarts.Parse("2"));
        Assert.Null(GameScreenRestarts.Parse("two yesterday"));
    }
}
