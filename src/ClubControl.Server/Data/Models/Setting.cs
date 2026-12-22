using System;
using ClubControl.Shared;

namespace ClubControl.Server.Data.Models;

/// <summary>Single-row table holding every General setting plus the server's own persistent identity.</summary>
public class Setting
{
    public int Id { get; set; } = 1;

    public Guid ServerId { get; set; } = Guid.NewGuid();

    public string ClubName { get; set; } = "ClubControl";
    public string LockScreenText { get; set; } = "";
    public LockScreenLanguage LockScreenLanguage { get; set; } = LockScreenLanguage.English;
    public AdminPanelLanguage AdminPanelLanguage { get; set; } = AdminPanelLanguage.Russian;
    public UiTheme UiTheme { get; set; } = UiTheme.Light;

    public int WarningMinutes1 { get; set; } = 5;
    public int WarningMinutes2 { get; set; } = 1;

    public AfterSessionAction AfterSessionAction { get; set; } = AfterSessionAction.CloseProcesses;
    public string ProcessListCsv { get; set; } = "steam.exe";

    /// <summary>More programs to close on PCs with the game screen, on top of the built-in list (<see cref="ProgramRules"/>).</summary>
    public string BlockedProgramsCsv { get; set; } = "";

    /// <summary>
    /// No longer used: PCs no longer unlock themselves after losing the server (replaced by the
    /// unlock hotkey, see <see cref="ClientUnlockPasswordHash"/>). The column is kept so no
    /// risky column-drop migration is needed.
    /// </summary>
    public int OfflineUnlockWaitSeconds { get; set; } = 60;

    /// <summary>PBKDF2 hash of the password that unlocks a locked client PC from its hotkey. Null = none set yet.</summary>
    public string? ClientUnlockPasswordHash { get; set; }

    /// <summary>Idle-locked PCs (not limit-reached, not mid-session) shut themselves down after this many minutes. 0 = disabled.</summary>
    public int AutoShutdownAfterMinutes { get; set; } = 1;

    public string? AdminPasswordHash { get; set; }

    /// <summary>What one cup (stakan) costs when sold with a bar drink. 0 until the admin sets it.</summary>
    public int BarCupPriceUzs { get; set; }

    /// <summary>
    /// The "Bar" switch (Settings > General). Off = the whole bar is hidden from the admin panel (Bar page, Sell button,
    /// Unpaid chip, "From the bar" in Add item, Reports > Bar). Nothing is deleted, so turning it on shows everything again.
    /// </summary>
    public bool BarEnabled { get; set; } = true;

    /// <summary>
    /// The one staff account (Settings > Staff, admin only): staff log in with this login and do the day-to-day work but
    /// cannot open Settings, update, change bar prices or see more than the current shift in Reports. Empty = no staff
    /// account (see <see cref="ClubControl.Shared.StaffAccount"/>).
    /// </summary>
    public string StaffLogin { get; set; } = "";

    /// <summary>PBKDF2 hash of the staff password. Null = no staff account.</summary>
    public string? StaffPasswordHash { get; set; }
}
