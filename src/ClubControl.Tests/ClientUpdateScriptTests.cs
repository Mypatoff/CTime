using ClubControl.Shared;
using Xunit;

namespace ClubControl.Tests;

public class ClientUpdateScriptTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ClubControl.UpdateScriptTests." + Guid.NewGuid().ToString("N"));

    public ClientUpdateScriptTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string MakeDir(params string[] parts)
    {
        var path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
        Directory.CreateDirectory(path);
        return path;
    }

    // ---- FindBuildFolder: what the updater accepts out of an extracted zip ----

    [Fact]
    public void FindBuildFolder_ExeAtZipRoot_UsesTheRoot()
    {
        var extract = MakeDir("a");
        File.WriteAllText(Path.Combine(extract, "App.exe"), "");

        Assert.Equal(extract, ClientUpdateScript.FindBuildFolder(extract, "App.exe"));
    }

    [Fact]
    public void FindBuildFolder_ExeInsideASingleWrapperFolder_UsesThatFolder()
    {
        var extract = MakeDir("b");
        var wrapper = MakeDir("b", "publish");
        File.WriteAllText(Path.Combine(wrapper, "App.exe"), "");

        Assert.Equal(wrapper, ClientUpdateScript.FindBuildFolder(extract, "App.exe"));
    }

    [Fact]
    public void FindBuildFolder_NoExe_Throws()
    {
        var extract = MakeDir("c");
        File.WriteAllText(Path.Combine(extract, "readme.txt"), "");

        Assert.Throws<InvalidDataException>(() => ClientUpdateScript.FindBuildFolder(extract, "App.exe"));
    }

    [Fact]
    public void FindBuildFolder_ExeOnlyDeeperThanOneWrapper_Throws()
    {
        var extract = MakeDir("d");
        var deep = MakeDir("d", "one", "two");
        File.WriteAllText(Path.Combine(deep, "App.exe"), "");

        Assert.Throws<InvalidDataException>(() => ClientUpdateScript.FindBuildFolder(extract, "App.exe"));
    }

    [Fact]
    public void FindBuildFolder_ExeInOneOfSeveralFolders_Throws()
    {
        var extract = MakeDir("e");
        File.WriteAllText(Path.Combine(MakeDir("e", "x"), "App.exe"), "");
        MakeDir("e", "y");

        Assert.Throws<InvalidDataException>(() => ClientUpdateScript.FindBuildFolder(extract, "App.exe"));
    }

    // ---- Build: the generated PowerShell ----

    private static string BuildScript(string installDir = @"C:\Club\Client", int exitWait = 60, int health = 90) =>
        ClientUpdateScript.Build(1234, @"C:\Temp\src", @"C:\Temp\extract", installDir, "App.exe",
            @"C:\Temp\backup", @"C:\Data\healthy.flag", exitWait, health);

    [Fact]
    public void Build_NeverAssignsTheReadOnlyPidVariable()
    {
        // $pid is a read-only built-in; assigning it makes the wait loop watch PowerShell itself forever.
        var script = BuildScript();

        Assert.DoesNotContain("$pid", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("$clientPid = 1234", script);
    }

    [Fact]
    public void Build_WaitsForExitWithTheGivenTimeoutAndHealthDeadline()
    {
        var script = BuildScript(exitWait: 7, health: 11);

        Assert.Contains("Wait-Process -Id $clientPid -Timeout 7", script);
        Assert.Contains("AddSeconds(11)", script);
    }

    [Fact]
    public void Build_BacksUpBeforeCopyingAndRestoresIfTheNewBuildIsNotHealthy()
    {
        var script = BuildScript();

        var backup = script.IndexOf("robocopy 'C:\\Club\\Client' 'C:\\Temp\\backup' /E", StringComparison.Ordinal);
        var copy = script.IndexOf("robocopy 'C:\\Temp\\src' 'C:\\Club\\Client'", StringComparison.Ordinal);
        var restore = script.IndexOf("robocopy 'C:\\Temp\\backup' 'C:\\Club\\Client' /MIR", StringComparison.Ordinal);

        Assert.True(backup >= 0 && copy > backup, "the install folder must be backed up before the new build is copied over it");
        Assert.True(restore >= 0, "a restore path must exist");
        Assert.Contains("if (-not (Test-Path 'C:\\Data\\healthy.flag')) { Restore-OldBuild; exit 3 }", script);
    }

    [Fact]
    public void Build_StopsBeforeTouchingTheInstallFolderIfTheBackupFails()
    {
        // A rollback from a half-made backup (robocopy /MIR) would delete files, so a failed backup must end the script first.
        var script = BuildScript();

        var backup = script.IndexOf("robocopy 'C:\\Club\\Client' 'C:\\Temp\\backup' /E", StringComparison.Ordinal);
        var abort = script.IndexOf("exit 4", StringComparison.Ordinal);
        var copy = script.IndexOf("robocopy 'C:\\Temp\\src' 'C:\\Club\\Client'", StringComparison.Ordinal);

        Assert.True(backup >= 0 && abort > backup && copy > abort, "the backup result must be checked before the new build is copied over the install folder");
        Assert.Contains("if ($LASTEXITCODE -ge 8) { Remove-Item -Recurse -Force 'C:\\Temp\\backup'", script);
    }

    [Fact]
    public void Build_WithoutADatabase_HasNoDatabaseSteps()
    {
        Assert.DoesNotContain("club.db", BuildScript());
    }

    [Fact]
    public void Build_WithADatabase_CopiesItBeforeTheSwapAndPutsItBackOnRollback()
    {
        var script = ClientUpdateScript.Build(1234, @"C:\Temp\src", @"C:\Temp\extract", @"C:\Club\Server", "App.exe",
            @"C:\Temp\backup", @"C:\Data\healthy.flag", 60, 90, @"C:\Data\club.db", @"C:\Temp\club-copy.db");

        var copyAside = script.IndexOf("Copy-Item 'C:\\Data\\club.db' 'C:\\Temp\\club-copy.db'", StringComparison.Ordinal);
        var swap = script.IndexOf("robocopy 'C:\\Temp\\src' 'C:\\Club\\Server'", StringComparison.Ordinal);
        var restoreFunction = script.IndexOf("function Restore-OldBuild", StringComparison.Ordinal);
        var putBack = script.IndexOf("Copy-Item 'C:\\Temp\\club-copy.db' 'C:\\Data\\club.db'", StringComparison.Ordinal);
        var startOld = script.IndexOf("Start-Process", restoreFunction, StringComparison.Ordinal);

        Assert.True(copyAside >= 0 && copyAside < swap, "the database must be copied before the new build is started");
        Assert.True(putBack > restoreFunction && putBack < startOld, "the copy must be put back before the old build starts again");

        // The files SQLite keeps beside the database travel with it, and a leftover one from the failed build is removed.
        Assert.Contains("Copy-Item 'C:\\Data\\club.db-wal' 'C:\\Temp\\club-copy.db-wal'", script);
        Assert.Contains("else { Remove-Item 'C:\\Data\\club.db-wal' -Force -ErrorAction SilentlyContinue }", script);
    }

    [Fact]
    public void Build_WithMutexName_HoldsItDuringTheSwapAndReleasesItBeforeEveryStart()
    {
        // The scheduled task relaunches the client every minute; holding the single-instance mutex makes that relaunch exit at once.
        var script = ClientUpdateScript.Build(1234, @"C:\Temp\src", @"C:\Temp\extract", @"C:\Club\Client", "App.exe",
            @"C:\Temp\backup", @"C:\Data\healthy.flag", singleInstanceMutexName: @"Global\Test.Mutex");

        var take = script.IndexOf("Mutex($false, 'Global\\Test.Mutex')", StringComparison.Ordinal);
        var backup = script.IndexOf("robocopy 'C:\\Club\\Client' 'C:\\Temp\\backup' /E", StringComparison.Ordinal);
        var copy = script.IndexOf("robocopy 'C:\\Temp\\src' 'C:\\Club\\Client'", StringComparison.Ordinal);

        // Going back to the old build takes it again: the new build had it, and the scheduled task could start that one once more.
        var restore = script.IndexOf("function Restore-OldBuild", StringComparison.Ordinal);
        var takeAgain = script.IndexOf("Take-Guard", restore, StringComparison.Ordinal);
        Assert.True(restore > 0 && takeAgain > script.IndexOf("Stop-Process", restore, StringComparison.Ordinal)
            && takeAgain < script.IndexOf("robocopy", restore, StringComparison.Ordinal), "the way back must hold the mutex while it copies");
        Assert.Contains("if ($script:guard) { return }", script); // after a failed copy it is still held, and must be free after one release

        Assert.True(take >= 0 && take < backup && backup < copy, "the mutex must be taken before anything in the install folder is touched");

        // Every Start-Process (new build, old build after rollback, old build after a failed backup) lets go of it first.
        var starts = 0;
        for (var i = script.IndexOf("Start-Process", StringComparison.Ordinal); i >= 0; i = script.IndexOf("Start-Process", i + 1, StringComparison.Ordinal))
        {
            starts++;
            Assert.Equal("Release-Guard; ", script.Substring(i - "Release-Guard; ".Length, "Release-Guard; ".Length));
        }
        Assert.True(starts >= 3);
    }

    [Fact]
    public void Build_WithoutMutexName_HasNoMutexSteps()
    {
        var script = BuildScript();

        Assert.DoesNotContain("Mutex", script);
        Assert.DoesNotContain("-Guard", script);
    }

    [Fact]
    public void Build_RobocopyCallsAreBoundedSoALockedFileCannotHangTheScript()
    {
        var script = BuildScript();

        foreach (var line in script.Split(Environment.NewLine).Where(l => l.Contains("robocopy")))
            Assert.Contains("/R:5 /W:2", line);
    }

    [Fact]
    public void Save_MarksTheFileAsUtf8BecauseWindowsPowerShellWouldReadCyrillicPathsWrongly()
    {
        var path = Path.GetTempFileName();
        try
        {
            ClientUpdateScript.Save(path, BuildScript(installDir: @"C:\Users\Владимир\Club"));

            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(path)[..3]);
            Assert.Contains(@"'C:\Users\Владимир\Club'", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Build_QuotesPathsSoAnApostropheCannotBreakOutOfTheString()
    {
        var script = BuildScript(installDir: @"C:\Bob's Club\Client");

        Assert.Contains(@"'C:\Bob''s Club\Client'", script);
    }
}
