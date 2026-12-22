namespace ClubControl.Shared;

/// <summary>
/// The per-account "Shell" registry value: the program Windows starts at logon instead of explorer.exe. Only ever the value of
/// the player's own account (HKCU), never the machine-wide one - see CLAUDE.md.
/// </summary>
public static class ShellCommand
{
    public const string RegistryKeyPath = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    public const string RegistryValueName = "Shell";
    public const string ExeName = "ClubControl.Shell.exe";

    /// <summary>Quoted, because the client is normally installed in "C:\Program Files".</summary>
    public static string ValueFor(string shellExePath) => $"\"{shellExePath}\"";

    public static bool IsOurs(string? value, string shellExePath) =>
        string.Equals(value?.Trim(), ValueFor(shellExePath), StringComparison.OrdinalIgnoreCase);

    /// <summary>Somebody else's shell (another kiosk program). ClubControl never replaces that one.</summary>
    public static bool IsForeign(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && !value.Contains(ExeName, StringComparison.OrdinalIgnoreCase)
        && !value.Trim().Trim('"').Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Splits a command line from a "Run" registry key into the program and its arguments. The path may be quoted or not; an
    /// unquoted path with spaces is found by trying longer and longer pieces, like Windows does.
    /// </summary>
    public static (string File, string Arguments) Split(string commandLine, Func<string, bool> fileExists)
    {
        var text = commandLine.Trim();

        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end < 0 ? (text[1..], "") : (text[1..end], text[(end + 1)..].Trim());
        }

        for (var space = text.IndexOf(' '); space > 0; space = text.IndexOf(' ', space + 1))
        {
            var candidate = text[..space];
            if (fileExists(candidate) || fileExists(candidate + ".exe"))
                return (candidate, text[(space + 1)..].Trim());
        }

        if (fileExists(text))
            return (text, "");

        var first = text.IndexOf(' ');
        return first < 0 ? (text, "") : (text[..first], text[(first + 1)..].Trim());
    }

    /// <summary>
    /// Task Manager's "Startup" switch, stored as bytes under StartupApproved: an odd first byte means switched off. No entry
    /// means the program was never switched off.
    /// </summary>
    public static bool IsStartupEnabled(byte[]? approved) => approved is null || approved.Length == 0 || approved[0] % 2 == 0;
}
