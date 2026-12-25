using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ClubControl.Client.Native;
using ClubControl.Shared;
using ClubControl.Shared.Games;
using Microsoft.Win32;

namespace ClubControl.Client.Services;

/// <summary>The Windows side of copying games and installing helpers. When and what is decided by <see cref="GameWorker"/>.</summary>
public sealed class GamePc : IGamePc
{
    private static readonly string CommonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    private static readonly string OwnDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>"http://192.168.1.10:5050": where the helpers are downloaded from. Set when the server was found.</summary>
    public string ServerUrl { get; set; } = "";

    /// <summary>The full paths of shortcuts that came with a game. Raised on a worker thread.</summary>
    public event Action<List<string>>? ShortcutsPlaced;

    public static readonly GameRoots Folders = new(GameFolder.Root,
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        AppContext.BaseDirectory);

    public GameRoots Roots => Folders;
    public string? Token => TokenStore.Load();
    public bool IsAdministrator => Environment.IsPrivilegedProcess;
    public long FreeBytes() => new DriveInfo(Path.GetPathRoot(Folders.Games)!).AvailableFreeSpace;
    public void FlushDisk() => DiskFlush.Run(Folders.Games);
    public void Log(string context, string message) => ClientLog.Info(context, message);

    // ---- desktop shortcuts ----

    public List<GameShortcut> ShortcutsOf(string game) => StaThread.Run(() =>
        new[] { CommonDesktop, OwnDesktop }
            .Where(Directory.Exists)
            .SelectMany(desktop => Directory.EnumerateFiles(desktop, "*.lnk"))
            .Where(path => GameFolder.IsSafeName(Path.GetFileName(path)) && StartsSomethingIn(game, path))
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(path => new GameShortcut(Path.GetFileName(path), File.ReadAllBytes(path)))
            .ToList());

    private static bool StartsSomethingIn(string game, string shortcut) =>
        ShortcutTarget.ProgramOf(shortcut) is { } program && WindowsPath.IsInside(program, Folders.PathOf(game));

    public void PlaceShortcuts(string game, List<GameShortcut> shortcuts)
    {
        var placed = StaThread.Run(() => shortcuts.Select(shortcut => PlaceShortcut(game, shortcut)).OfType<string>().ToList());
        if (placed.Count > 0)
            ShortcutsPlaced?.Invoke(placed);
    }

    /// <summary>Its full path on this PC's desktop, or null when it was not placed.</summary>
    private static string? PlaceShortcut(string game, GameShortcut shortcut)
    {
        // Looked at before it gets onto the desktop: only a shortcut to this very game is accepted.
        var checkedFile = Path.Combine(Path.GetTempPath(), $"ctime-{Guid.NewGuid():N}.lnk");
        try
        {
            File.WriteAllBytes(checkedFile, shortcut.Data);
            if (!StartsSomethingIn(game, checkedFile))
            {
                ClientLog.Info("GamePc", $"Shortcut {shortcut.Name} does not start {game}, left out.");
                return null;
            }

            var existing = new[] { CommonDesktop, OwnDesktop }.Select(desktop => Path.Combine(desktop, shortcut.Name)).FirstOrDefault(File.Exists);
            if (existing is not null && !StartsSomethingIn(game, existing))
            {
                ClientLog.Info("GamePc", $"{existing} belongs to something else, left as it is.");
                return null;
            }

            foreach (var target in existing is not null ? new[] { existing } : new[] { Path.Combine(CommonDesktop, shortcut.Name), Path.Combine(OwnDesktop, shortcut.Name) })
            {
                try
                {
                    File.WriteAllBytes(target, shortcut.Data);
                    return target;
                }
                catch (UnauthorizedAccessException)
                {
                    // The desktop of all accounts needs administrator rights; then the one of this account has to do.
                }
            }

            ClientLog.Info("GamePc", $"Windows does not let us put {shortcut.Name} on the desktop.");
            return null;
        }
        catch (IOException ex)
        {
            ClientLog.Error("GamePc.PlaceShortcut", ex); // the game itself is there; a missing icon must not make it look failed
            return null;
        }
        finally
        {
            File.Delete(checkedFile);
        }
    }

    // ---- viruses, firewall ----

    public VirusScanResult Scan(string folder, CancellationToken stop)
    {
        var notChecked = new VirusScanResult(false, new List<string>());
        var scanner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        if (!File.Exists(scanner))
            return notChecked;

        try
        {
            // Without "-DisableRemediation" Defender would delete what it finds, and many games have a crack it does not like. The
            // admin decides instead.
            var (exitCode, output) = HiddenProgram.Run(scanner, $"-Scan -ScanType 3 -File \"{folder}\" -DisableRemediation", TimeSpan.FromHours(2), stop);
            var result = DefenderOutput.Read(output);
            if (!result.Checked)
                Log("GamePc.Scan", $"Windows Defender did not scan {folder} (exit code {exitCode}): {output.Trim()}");
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ClientLog.Error("GamePc.Scan", ex);
            return notChecked;
        }
    }

    public void AllowIncoming()
    {
        try
        {
            // Deleted first, so there is never a second one (see FirewallRuleCommands).
            HiddenProgram.Run("netsh.exe", FirewallRuleCommands.DeleteRuleArguments(NetworkConstants.GamesFirewallRule), TimeSpan.FromSeconds(20));
            var (exitCode, output) = HiddenProgram.Run("netsh.exe", FirewallRuleCommands.AddLocalNetworkRuleArguments(
                NetworkConstants.GamesFirewallRule, GameSender.DefaultPort, Environment.ProcessPath!), TimeSpan.FromSeconds(20));
            if (exitCode != 0)
                Log("GamePc.Firewall", $"Other PCs may not be able to copy games from this one: {output.Trim()}");
        }
        catch (Exception ex)
        {
            ClientLog.Error("GamePc.Firewall", ex);
        }
    }

    // ---- Visual C++, DirectX ----

    public List<GameHelper> MissingHelpers()
    {
        var folder64 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var folder32 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
        return GameHelpers.Missing((is64Bit, file) => File.Exists(Path.Combine(is64Bit ? folder64 : folder32, file)), InstalledPrograms());
    }

    private static List<string> InstalledPrograms()
    {
        var names = new List<string>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var programs = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var id in programs?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var program = programs!.OpenSubKey(id);
                if (program?.GetValue("DisplayName") is string name)
                    names.Add(name);
            }
        }

        return names;
    }

    public async Task<(bool Installed, bool NeedsRestart, string Error)> InstallAsync(GameHelper helper, GameHelperFile file, CancellationToken stop)
    {
        // Next to the client (Program Files), not in the player's Temp folder: the installers run with administrator rights, and
        // there a player's program could swap a file or add a DLL.
        var folder = Path.Combine(AppContext.BaseDirectory, "HelperSetup");
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);
            var setup = Path.Combine(folder, "setup.exe");
            await DownloadAsync(file, setup, stop);

            // Held open so that nobody can swap the file between the check and the start.
            await using (var held = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!Convert.ToHexString(await SHA256.HashDataAsync(held, stop)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    return (false, false, "the downloaded file is not the one the server signed");

                return await Task.Run(() => Install(helper, setup, folder, stop), CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return (false, false, ex.Message);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception) { /* an installer may still hold a file; the next one deletes it */ }
        }
    }

    private async Task DownloadAsync(GameHelperFile file, string to, CancellationToken stop)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        await FileDownload.ToFileAsync(http, $"{ServerUrl}{NetworkConstants.GameHelpersRoute}/{Uri.EscapeDataString(file.Name)}", to, TimeSpan.FromMinutes(1), stop);
    }

    private const int InstallAttempts = 4;

    private static (bool Installed, bool NeedsRestart, string Error) Install(GameHelper helper, string setup, string folder, CancellationToken stop)
    {
        var atMost = TimeSpan.FromMinutes(15);
        if (helper.Id == GameHelpers.DirectXId)
        {
            // This one only unpacks itself; the real setup is one of the files that come out.
            var unpacked = Directory.CreateDirectory(Path.Combine(folder, "directx")).FullName;
            HiddenProgram.Run(setup, $"/Q /T:\"{unpacked}\"", atMost);
            setup = Path.Combine(unpacked, "DXSETUP.exe");
            if (!File.Exists(setup))
                return (false, false, "the DirectX package could not be unpacked");
        }

        // Windows installs only one thing at a time: right after another package, or while Windows Update works, a setup can fail
        // that is fine a moment later. An installer that has started is never ended halfway, only the waiting is.
        for (var attempt = 1; ; attempt++)
        {
            var (exitCode, _) = HiddenProgram.Run(setup, helper.Arguments, atMost);
            var (installed, needsRestart) = GameHelpers.ReadExitCode(exitCode);
            if (installed || attempt == InstallAttempts)
                return (installed, needsRestart, installed ? "" : $"exit code {exitCode}");

            ClientLog.Info("GamePc.Install", $"{helper.Name}: exit code {exitCode}, trying again.");
            if (stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(15 * attempt)))
                stop.ThrowIfCancellationRequested();
        }
    }
}
