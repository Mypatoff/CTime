using System.Diagnostics;

namespace ClubControl.Shared;

/// <summary>
/// A game that is started by a script (.bat, .cmd). It runs without its black window: Windows 11 may show that in Windows Terminal,
/// where a player could open a command line. The game itself opens as usual. A script that asks something cannot be answered.
/// </summary>
public static class ScriptFile
{
    public static bool Is(string path) =>
        path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

    public static ProcessStartInfo StartInfo(string script, string arguments, string folder) =>
        // The outer quotes are for cmd: it takes them off, and what is left is the script in its own quotes and its arguments.
        new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c \"\"{script}\" {arguments}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = folder,
        };
}
