namespace ClubControl.Shared.Dto;

/// <summary>The subset of the server's General settings the client needs. Sent via ApplySettings.</summary>
public class ClientSettingsDto
{
    public string ClubName { get; set; } = "CTime";
    public string LockScreenText { get; set; } = "";
    public LockScreenLanguage LockScreenLanguage { get; set; } = LockScreenLanguage.English;

    public int WarningMinutes1 { get; set; } = 5;
    public int WarningMinutes2 { get; set; } = 1;

    public AfterSessionAction AfterSessionAction { get; set; } = AfterSessionAction.CloseProcesses;
    public string ProcessListCsv { get; set; } = "";

    /// <summary>
    /// PBKDF2 hash of the staff unlock password (Setting.ClientUnlockPasswordHash). The client
    /// caches it on disk so the unlock hotkey still works with no server reachable. Null = none set.
    /// </summary>
    public string? UnlockPasswordHash { get; set; }

    // Safe default is 0 (disabled) rather than mirroring the server's default: a client that
    // hasn't synced real settings yet (e.g. still searching for the server at boot) must never
    // shut itself down on a stale/default value. 0 means disabled.
    public int AutoShutdownAfterMinutes { get; set; } = 0;

    /// <summary>
    /// This PC's "Game screen" tick (Pc.GameScreen): the game screen instead of the Windows desktop. Null = the server did not
    /// say (an older server, or a PC that is not set up yet), and then the client leaves the PC as it is.
    /// </summary>
    public bool? GameScreen { get; set; }

    /// <summary>More programs to close on a PC with the game screen, on top of the built-in list (see ProgramRules).</summary>
    public string BlockedProgramsCsv { get; set; } = "";

    /// <summary>
    /// Only for clients that still have the old launcher (0.1.1 builds from 49fd20e, and 0.1.2); every other client ignores it. False tells
    /// them to stop being the Windows shell: locked and idle, they remove their own Shell value and restart the PC. "Update client" does not
    /// work before that. The server always sends false. Keep the name: the old clients look for exactly this one.
    /// </summary>
    public bool? LauncherMode { get; set; }
}
