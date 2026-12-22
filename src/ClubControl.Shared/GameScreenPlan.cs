using System.Globalization;

namespace ClubControl.Shared;

/// <summary>What the client should do next about the game screen.</summary>
public enum GameScreenStep
{
    None,

    /// <summary>Write the Shell value. Nothing visible happens until Windows starts the next time.</summary>
    SetShell,

    /// <summary>Remove the Shell value: Windows starts its normal desktop the next time.</summary>
    ClearShell,

    /// <summary>What runs now is not what the Shell value says: restart the PC (only while it is locked and idle).</summary>
    Restart,

    /// <summary>The game screen program is gone: start it again.</summary>
    StartGameScreen,

    /// <summary>It does not work on this PC: back to the normal Windows desktop, and stay there.</summary>
    GiveUp,
}

/// <summary>What the client sees on the PC right now.</summary>
public sealed record GameScreenFacts
{
    /// <summary>The PC's "Game screen" tick on the server. Null = not told yet (no server, or an old one): leave things as they are.</summary>
    public bool? Wanted { get; init; }

    public bool ShellIsOurs { get; init; }
    public bool ShellIsForeign { get; init; }

    /// <summary>ClubControl.Shell.exe is installed next to the client.</summary>
    public bool ProgramExists { get; init; } = true;

    /// <summary>The game screen program is running.</summary>
    public bool Running { get; init; }

    /// <summary>The normal Windows desktop with its taskbar is there.</summary>
    public bool DesktopOpen { get; init; }

    /// <summary>An earlier <see cref="GameScreenStep.GiveUp"/> still counts.</summary>
    public bool GaveUp { get; init; }

    /// <summary>Locked for a while and nobody is typing the password: a restart disturbs nobody.</summary>
    public bool IdleLocked { get; init; }

    /// <summary>For how long neither the game screen nor the desktop has been there.</summary>
    public int SecondsMissing { get; init; }

    /// <summary>How often the program was started again in the last minutes.</summary>
    public int RecentStarts { get; init; }

    /// <summary>Automatic restarts since the game screen last worked.</summary>
    public int RestartsWithoutSuccess { get; init; }

    public TimeSpan? SinceLastRestart { get; init; }
}

/// <summary>
/// The rules for turning the game screen on and off and for keeping it alive. Pure decisions, unit-tested, because a mistake here
/// means a restart loop or a black screen; the client's GameScreen class does what comes out.
/// Not asked while staff have the PC open for repair.
/// </summary>
public static class GameScreenPlan
{
    /// <summary>Winlogon and the client start at about the same time, so the program gets a moment to appear by itself.</summary>
    public const int MissingSecondsBeforeStart = 10;

    public const int MaxRecentStarts = 3;
    public const int MaxRestartsWithoutSuccess = 2;
    public static readonly TimeSpan MinTimeBetweenRestarts = TimeSpan.FromMinutes(10);

    public static GameScreenStep Decide(GameScreenFacts facts)
    {
        if (facts.ShellIsForeign)
            return GameScreenStep.None;

        var wanted = (facts.Wanted ?? facts.ShellIsOurs) && !facts.GaveUp;

        if (!wanted)
        {
            if (facts.ShellIsOurs)
                return GameScreenStep.ClearShell;

            // Turned off, but the game screen is still what players see until the next start of Windows.
            return facts.Running && !facts.DesktopOpen && MayRestart(facts) ? GameScreenStep.Restart : GameScreenStep.None;
        }

        // A Shell value that points to a missing program is a black screen at the next logon.
        if (!facts.ProgramExists)
            return facts.ShellIsOurs ? GameScreenStep.GiveUp : GameScreenStep.None;

        if (!facts.ShellIsOurs)
            return GameScreenStep.SetShell;

        if (facts.DesktopOpen)
        {
            // Just turned on, or left over from a repair. Still the normal desktop after several restarts means Windows does not
            // follow the Shell value here: stop, instead of restarting this PC every time it is idle.
            if (facts.RestartsWithoutSuccess >= MaxRestartsWithoutSuccess)
                return GameScreenStep.GiveUp;

            return MayRestart(facts) ? GameScreenStep.Restart : GameScreenStep.None;
        }

        if (facts.Running || facts.SecondsMissing < MissingSecondsBeforeStart)
            return GameScreenStep.None;

        return facts.RecentStarts >= MaxRecentStarts ? GameScreenStep.GiveUp : GameScreenStep.StartGameScreen;
    }

    /// <summary>
    /// Are programs being blocked? Only while the game screen is what players really have, or when it had to give up on a PC that
    /// should have it. Never during a repair; not before the first restart, so nobody's running session changes.
    /// </summary>
    public static bool IsBlocking(bool? wanted, bool shellIsOurs, bool desktopOpen, bool gaveUp, bool inRepair) =>
        !inRepair && ((shellIsOurs && !desktopOpen) || (wanted == true && gaveUp));

    /// <summary>
    /// The Windows desktop is open from a repair and the server sends <paramref name="command"/>: must the desktop go away first,
    /// so that the player does not get all of Windows? Not when staff repair during a session and the server only repeats that same
    /// session (it does so about every 30 seconds) - then the repair goes on.
    /// </summary>
    public static bool ClosesDesktopBefore(CommandType command, bool repairDuringSession) => command switch
    {
        CommandType.StartSession or CommandType.Unlock => true,
        CommandType.UpdateSession => !repairDuringSession,
        _ => false,
    };

    /// <summary>
    /// When a repair is closed, is this program (with a window) one that staff opened during it? Those are ended. What ran before
    /// belongs to the player, and Windows' own programs and ClubControl are never touched.
    /// </summary>
    public static bool IsLeftFromRepair(string processName, DateTime startedUtc, DateTime repairStartedUtc) =>
        startedUtc > repairStartedUtc && !ProcessNameList.IsProtected(processName);

    private static bool MayRestart(GameScreenFacts facts) =>
        facts.IdleLocked
        // A negative time means the PC's clock was moved back; that must not block restarts for ever.
        && (facts.SinceLastRestart is not { } since || since < TimeSpan.Zero || since >= MinTimeBetweenRestarts);
}

/// <summary>How often the client restarted the PC for the game screen without it working since. Kept in a file, because a restart forgets everything else.</summary>
public readonly record struct GameScreenRestarts(int Count, DateTime LastUtc)
{
    public const string FileName = "game-screen-restarts.txt";

    public string Format() => $"{Count} {LastUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)}";

    /// <summary>Anything unreadable counts as "none yet".</summary>
    public static GameScreenRestarts? Parse(string? text)
    {
        var parts = (text ?? "").Trim().Split(' ', 2);
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var last)
                ? new GameScreenRestarts(count, last)
                : null;
    }
}
