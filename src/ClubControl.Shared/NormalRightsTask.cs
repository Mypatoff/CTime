namespace ClubControl.Shared;

/// <summary>
/// The PowerShell script the client uses to start the game screen (or explorer) with the player's normal rights. The client
/// itself runs with the highest rights, and everything it starts directly - so every game started from the game screen - would
/// inherit them. A scheduled task with run level "Limited" is Windows' own way to step down.
/// </summary>
public static class NormalRightsTask
{
    public const string TaskName = "ClubControl Game Screen";

    public static string BuildScript(string exePath) => string.Join(Environment.NewLine,
        "$ErrorActionPreference = 'Stop'",
        $"$action = New-ScheduledTaskAction -Execute {Q(exePath)}",
        "$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name",
        "$principal = New-ScheduledTaskPrincipal -UserId $user -RunLevel Limited -LogonType Interactive",
        // Priority 5 = normal. The default (7) is "below normal", which every game started from there would inherit.
        // No time limit: the default stops the program after 72 hours.
        "$settings = New-ScheduledTaskSettingsSet -Priority 5 -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances Parallel",
        $"Register-ScheduledTask -TaskName {Q(TaskName)} -Action $action -Principal $principal -Settings $settings -Force | Out-Null",
        $"Start-ScheduledTask -TaskName {Q(TaskName)}");

    private static string Q(string value) => "'" + value.Replace("'", "''") + "'";
}
