namespace ClubControl.Shared.Games;

/// <summary>
/// Reads what Windows Defender's command line scanner (MpCmdRun.exe) prints. Its exit code is no help: 2 means both "found
/// something" and "could not scan".
/// </summary>
public static class DefenderOutput
{
    public static VirusScanResult Read(string output)
    {
        // "Threat                  : HackTool:Win32/Keygen"
        var threats = output.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("Threat ", StringComparison.OrdinalIgnoreCase) && line.Contains(':'))
            .Select(line => line[(line.IndexOf(':') + 1)..].Trim())
            .Where(name => name.Length > 0)
            .Distinct()
            .ToList();

        var foundNothing = output.Contains("found no threats", StringComparison.OrdinalIgnoreCase);
        return new VirusScanResult(foundNothing || threats.Count > 0, threats);
    }
}
