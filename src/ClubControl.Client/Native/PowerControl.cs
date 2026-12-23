using System.Diagnostics;

namespace ClubControl.Client.Native;

/// <summary>Runs the built-in Windows shutdown.exe. No registry/policy changes involved.</summary>
public static class PowerControl
{
    // "/f": without asking open programs first. One with unsaved work would hold it up, and this client, with its lock screen, ends as
    // soon as Windows starts to shut down - so somebody could press "Cancel" and have an open PC.
    public static void Shutdown() => Run("/s /f /t 0");

    public static void Restart() => Run("/r /f /t 0");

    private static void Run(string arguments) =>
        Process.Start(new ProcessStartInfo("shutdown", arguments) { CreateNoWindow = true, UseShellExecute = false });
}
