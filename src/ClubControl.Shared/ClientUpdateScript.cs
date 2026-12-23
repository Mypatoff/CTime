using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ClubControl.Shared;

/// <summary>
/// The pure, testable parts of "Update client": picking the build folder out of an extracted zip
/// and writing the PowerShell script that swaps the files. Kept here, not in the Windows-only
/// client project, so the cross-platform tests can check them.
/// </summary>
public static class ClientUpdateScript
{
    /// <summary>
    /// A freshly started client writes this file after its first successful heartbeat. The update
    /// script waits for it to tell a healthy new build from one that starts and then dies.
    /// </summary>
    public static readonly string HealthMarkerPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ClubControl", "client-healthy.flag");

    /// <summary>
    /// Name of the client's single-instance mutex (App.xaml.cs uses the same constant). The update script holds it
    /// while it swaps files, so a copy of the OLD build started by the 1-minute scheduled task cannot start and lock the files.
    /// </summary>
    public const string ClientSingleInstanceMutexName = "Global\\ClubControl.Client.SingleInstance";

    // robocopy's default is 1,000,000 retries 30 s apart, i.e. a locked file hangs the script. A few quick retries, then fail.
    private const string RobocopyRetry = "/R:5 /W:2";

    /// <summary>
    /// The folder inside the extracted zip that actually holds the client exe. Normally the zip
    /// root, but zipping the publish folder itself (instead of its contents) adds one wrapper
    /// folder, so that is accepted too. Anything else is rejected - copying a zip that has no exe
    /// over the install folder would "update" nothing and leave the admin guessing.
    /// </summary>
    public static string FindBuildFolder(string extractDir, string exeName)
    {
        if (File.Exists(Path.Combine(extractDir, exeName)))
            return extractDir;

        var subDirs = Directory.GetDirectories(extractDir);
        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], exeName)))
            return subDirs[0];

        throw new InvalidDataException($"Update zip does not contain {exeName}.");
    }

    /// <summary>
    /// How to start the script. "-NoProfile": it runs with admin rights, and the profile is a file of the player.
    /// </summary>
    public static string PowerShellArguments(string scriptPath) => $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"";

    /// <summary>
    /// Saves the script with the mark that says "this is UTF-8" (BOM). Without it Windows PowerShell reads the file in the old code
    /// page, and with a Windows account like "Владимир" in the paths the script would not even start - after the program has closed itself.
    /// </summary>
    public static void Save(string scriptPath, string script) => File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    /// <summary>
    /// Waits for the old client to exit (so its exe/dll files are no longer locked), backs up the
    /// install folder, copies the new build over it and starts it. If the new build does not report
    /// healthy (see <see cref="HealthMarkerPath"/>) within <paramref name="healthSeconds"/>, the
    /// backup is restored and the old build is started again - a bad build costs a minute on that
    /// PC, not a manual reinstall.
    /// <para>
    /// If the backup itself fails (disk full, folder locked) nothing has been replaced yet, so the old
    /// build is simply started again and the script stops: a rollback from a half-made backup would
    /// delete files instead of restoring them.
    /// </para>
    /// <para>
    /// The server passes <paramref name="databasePath"/> and <paramref name="databaseCopyPath"/>: its
    /// database is copied once the old server has exited, and put back on a rollback. A new build may
    /// upgrade club.db before it fails, and the old build must not be started on a newer database.
    /// </para>
    /// <para>
    /// <paramref name="singleInstanceMutexName"/> (client only): the script takes this mutex once the old process has exited
    /// and keeps it until it starts a client itself. The scheduled task relaunches the client every minute; without the
    /// mutex that relaunch could start the old build in the middle of the swap, lock its files, and even write the health marker.
    /// </para>
    /// <para>
    /// <paramref name="companionProcess"/> (client only): the game screen program, which runs from the same folder and would keep
    /// its files locked. It is ended before files are replaced; the client that starts afterwards brings it back.
    /// </para>
    /// </summary>
    public static string Build(int clientPid, string sourceDir, string extractDir, string installDir, string exeName,
        string backupDir, string markerPath, int exitWaitSeconds = 60, int healthSeconds = 90,
        string? databasePath = null, string? databaseCopyPath = null, string? singleInstanceMutexName = null,
        string? companionProcess = null)
    {
        var exePath = Path.Combine(installDir, exeName);
        var processName = Path.GetFileNameWithoutExtension(exeName);

        var withDatabase = databasePath is not null && databaseCopyPath is not null;
        var withGuard = singleInstanceMutexName is not null;

        // Every place that starts a client first lets go of the mutex, or the client would exit as "a second copy".
        var release = withGuard ? "Release-Guard; " : "";
        var startOld = $"{release}Start-Process -FilePath {Q(exePath)} -WorkingDirectory {Q(installDir)}";

        var lines = new List<string>
        {
            // Not named $pid: that is a read-only built-in in PowerShell (the script's own process
            // id), so assigning to it fails and the wait below would never end.
            $"$clientPid = {clientPid}",
            // Gives up instead of waiting forever; the old client is left untouched.
            $"Wait-Process -Id $clientPid -Timeout {exitWaitSeconds} -ErrorAction SilentlyContinue",
            "if (Get-Process -Id $clientPid -ErrorAction SilentlyContinue) { exit 1 }",
            "Start-Sleep -Seconds 1",
        };

        if (withGuard)
            lines.AddRange(GuardSteps(singleInstanceMutexName!, processName));

        // After the guard: from here on no client is running that would start it again.
        if (companionProcess is not null)
            lines.Add(EndCompanion(companionProcess));

        lines.AddRange(new[]
        {
            $"function Restore-OldBuild {{",
            $"    Get-Process -Name {Q(processName)} -ErrorAction SilentlyContinue | Stop-Process -Force",
            // The mutex was given back for the new build; without it the scheduled task could start that build again meanwhile.
            $"    {(withGuard ? "Take-Guard" : "")}",
            $"    {(companionProcess is null ? "" : EndCompanion(companionProcess))}",
            "    Start-Sleep -Seconds 2",
        });

        if (withDatabase)
            lines.AddRange(DatabaseSteps(databasePath!, databaseCopyPath!, restore: true, indent: "    "));

        lines.AddRange(new[]
        {
            $"    robocopy {Q(backupDir)} {Q(installDir)} /MIR {RobocopyRetry} | Out-Null",
            $"    {startOld}",
            "}",

            $"if (Test-Path {Q(backupDir)}) {{ Remove-Item -Recurse -Force {Q(backupDir)} }}",
            $"robocopy {Q(installDir)} {Q(backupDir)} /E {RobocopyRetry} | Out-Null",
            // robocopy: 0-7 mean "copied (some/none)", 8 and up mean something failed. The install folder is still
            // untouched here, so the old build just starts again; Restore-OldBuild would mirror a broken backup over it.
            $"if ($LASTEXITCODE -ge 8) {{ Remove-Item -Recurse -Force {Q(backupDir)} -ErrorAction SilentlyContinue; {startOld}; exit 4 }}",
        });

        if (withDatabase)
        {
            lines.Add("try {");
            lines.AddRange(DatabaseSteps(databasePath!, databaseCopyPath!, restore: false, indent: "    "));
            lines.Add($"}} catch {{ Remove-Item -Recurse -Force {Q(backupDir)} -ErrorAction SilentlyContinue; {startOld}; exit 4 }}");
        }

        lines.AddRange(new[]
        {
            $"robocopy {Q(sourceDir)} {Q(installDir)} /E /IS /IT {RobocopyRetry} | Out-Null",
            "if ($LASTEXITCODE -ge 8) { Restore-OldBuild; exit 2 }",

            $"Remove-Item {Q(markerPath)} -Force -ErrorAction SilentlyContinue",
            startOld,
            $"$deadline = (Get-Date).AddSeconds({healthSeconds})",
            $"while (-not (Test-Path {Q(markerPath)}) -and (Get-Date) -lt $deadline) {{ Start-Sleep -Seconds 1 }}",
            $"if (-not (Test-Path {Q(markerPath)})) {{ Restore-OldBuild; exit 3 }}",

            $"Remove-Item -Recurse -Force {Q(extractDir)} -ErrorAction SilentlyContinue",
            $"Remove-Item -Recurse -Force {Q(backupDir)} -ErrorAction SilentlyContinue",
        });

        if (withDatabase)
        {
            foreach (var suffix in DatabaseFileSuffixes)
                lines.Add($"Remove-Item {Q(databaseCopyPath! + suffix)} -Force -ErrorAction SilentlyContinue");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Takes the single-instance mutex so no client can start during the swap. A client that the scheduled task already
    /// relaunched holds it, so such a leftover process is stopped first. If the mutex still cannot be had the update goes on
    /// anyway (the robocopy retries and the health check still protect it); nothing here can end the script.
    /// </summary>
    private static IEnumerable<string> GuardSteps(string mutexName, string processName) => new[]
    {
        "$guard = $null",
        "function Take-Guard {",
        "    if ($script:guard) { return }", // still ours; taken twice it would also have to be given back twice
        "    try {",
        $"        $script:guard = New-Object System.Threading.Mutex($false, {Q(mutexName)})",
        // An abandoned mutex (its owner was killed) is still ours once WaitOne throws.
        "        try { $held = $script:guard.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $held = $true }",
        "        if (-not $held) {",
        $"            Get-Process -Name {Q(processName)} -ErrorAction SilentlyContinue | Stop-Process -Force",
        "            try { $held = $script:guard.WaitOne(10000) } catch [System.Threading.AbandonedMutexException] { $held = $true }",
        "        }",
        "    } catch { }",
        "}",
        "function Release-Guard { if ($guard) { try { $guard.ReleaseMutex() } catch { }; $guard.Dispose(); $script:guard = $null } }",
        "Take-Guard",
    };

    /// <summary>
    /// Ends the game screen program. With taskkill and not Stop-Process: Windows starts its shell again when it ends with an
    /// unexpected exit code, and only taskkill's (1) counts as "ended on purpose".
    /// </summary>
    private static string EndCompanion(string processName) => $"& taskkill.exe /F /IM {Q(processName + ".exe")} 2>$null | Out-Null";

    // The database file plus the files SQLite keeps beside it while the database is open (or after a crash).
    private static readonly string[] DatabaseFileSuffixes = { "", "-wal", "-shm" };

    /// <summary>Copies the database aside (<paramref name="restore"/> false) or puts that copy back (true). A file that is not there is removed from the target, so the two never mix.</summary>
    private static IEnumerable<string> DatabaseSteps(string databasePath, string copyPath, bool restore, string indent)
    {
        foreach (var suffix in DatabaseFileSuffixes)
        {
            var from = Q((restore ? copyPath : databasePath) + suffix);
            var to = Q((restore ? databasePath : copyPath) + suffix);
            // Making the copy must succeed (a failure aborts the update). Putting it back must not stop the script:
            // the old build still has to be started, whatever happens to the copy.
            var onError = restore ? "Continue" : "Stop";
            yield return $"{indent}if (Test-Path {from}) {{ Copy-Item {from} {to} -Force -ErrorAction {onError} }} else {{ Remove-Item {to} -Force -ErrorAction SilentlyContinue }}";
        }
    }

    // Single-quoted PowerShell string: nothing inside is expanded, only ' needs doubling.
    private static string Q(string value) => "'" + value.Replace("'", "''") + "'";
}
