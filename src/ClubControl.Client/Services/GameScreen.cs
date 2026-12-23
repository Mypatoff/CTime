using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClubControl.Client.Native;
using ClubControl.Shared;
using ClubControl.Shared.Dto;
using Microsoft.Win32;

namespace ClubControl.Client.Services;

/// <summary>
/// Everything the client does about the game screen (SPEC 7d): turns it on and off for this PC, keeps it running, opens the real
/// Windows desktop during a repair, and closes programs players may not use. What to do when is decided by
/// <see cref="GameScreenPlan"/>. The game screen itself is a separate program (ClubControl.Shell) with normal rights.
/// Used on the UI thread only.
/// </summary>
public sealed class GameScreen
{
    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ClubControl");
    private static readonly string RestartsFile = Path.Combine(DataFolder, GameScreenRestarts.FileName);

    // Holds the client version that gave up: the next version gets a new chance.
    private static readonly string FailedFile = Path.Combine(DataFolder, "game-screen-failed.txt");

    private static readonly string ShellExe = Path.Combine(AppContext.BaseDirectory, ShellCommand.ExeName);
    private static readonly string ExplorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    private static readonly TimeSpan IdleBeforeRestart = TimeSpan.FromSeconds(30);
    // A short network failure also locks a PC in repair. Staff may have an installation running there, so they get time to unlock
    // it again. Nobody can play meanwhile: a session that starts restarts the PC first.
    private static readonly TimeSpan IdleBeforeRestartAfterRepair = TimeSpan.FromMinutes(15);
    // "Update client" starts this client and then waits for its first heartbeat; a restart would interrupt that.
    private static readonly TimeSpan RunningBeforeRestart = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RecentStart = TimeSpan.FromMinutes(3);

    private readonly ProgramBlocker _blocker = new();
    private readonly Stopwatch _clientRunning = Stopwatch.StartNew();
    private readonly Stopwatch _idle = new();
    private readonly Stopwatch _missing = new();
    private readonly List<DateTime> _starts = new();

    private bool? _wanted;
    private bool _gaveUp;
    private GameScreenRestarts? _restarts;

    // Repair: set from the moment the Windows desktop was asked for until it is there.
    private Stopwatch? _openingDesktop;
    private bool _startedExplorerOurselves;
    private bool _desktopFromRepair;
    private DateTime _repairStartedUtc;
    private Task<bool>? _returning;

    private ProgramRules? _rules;
    private (DateTime ConfigWritten, string UsbDrives) _rulesMadeFrom;

    /// <summary>A program was closed while the player was looking at it. Raised on a worker thread.</summary>
    public event Action<string>? ProgramClosed;

    /// <summary>
    /// The PC is being restarted; nothing else should happen any more. Only for two minutes: if Windows did not restart after
    /// all, the PC must listen to the server again.
    /// </summary>
    public bool IsRestarting => _restarting is { } since && since.Elapsed < TimeSpan.FromMinutes(2);

    private Stopwatch? _restarting;

    public GameScreen()
    {
        _blocker.Closed += name => ProgramClosed?.Invoke(name);
        _restarts = GameScreenRestarts.Parse(ReadFile(RestartsFile));
        _gaveUp = ReadFile(FailedFile) == MachineIdentity.GetClientVersion();
    }

    /// <summary>This PC has the game screen (or should get it), so staff may choose games.</summary>
    public bool IsUsed => _wanted ?? ShellCommand.IsOurs(ReadShellValue(), ShellExe);

    /// <summary>
    /// Players on this PC do not get all of Windows: it has the game screen, or still shows it because the tick was only just
    /// turned off.
    /// </summary>
    public bool LimitsPlayers => IsUsed || GameScreenSignal.IsRunning();

    /// <summary>
    /// The Windows desktop was opened over the game screen and must go away again (<see cref="ReturnAsync"/>): leaving it open
    /// would give the next player all of Windows.
    /// </summary>
    public bool NeedsReturnAfterRepair => _desktopFromRepair && _wanted != false && !_gaveUp;

    public void ApplySettings(ClientSettingsDto settings)
    {
        GameScreenStore.Update(config =>
        {
            config.BlockedProgramsCsv = settings.BlockedProgramsCsv;
            config.ClubName = settings.ClubName;
            config.Language = settings.LockScreenLanguage;
        });

        if (settings.GameScreen is null)
            return;

        _wanted = settings.GameScreen;
        if (_wanted == true)
            FollowDesktop();
        if (_wanted == false && _gaveUp)
        {
            // Turning it off and on again is how the admin says "try once more".
            _gaveUp = false;
            DeleteFile(FailedFile);
            ForgetRestarts();
        }
    }

    /// <summary>
    /// Games that were just sent to this PC, by their desktop shortcuts. They follow the desktop anyway, unless staff chose the
    /// games of this PC; then they are added to that choice, because the admin sent them here on purpose.
    /// </summary>
    public void AddGames(List<string> shortcuts)
    {
        if (!GameScreenStore.Load().IsChosenByStaff)
        {
            if (IsUsed)
                FollowDesktop();
            return;
        }

        GameScreenStore.Update(config =>
            config.Games.AddRange(shortcuts.Where(shortcut => !config.Games.Contains(shortcut, StringComparer.OrdinalIgnoreCase))));
    }

    /// <summary>The number the game screen shows at the top.</summary>
    public void SetPcNumber(int? number) => GameScreenStore.Update(config => config.PcNumber = number);

    /// <summary>Called every second.</summary>
    /// <param name="inRepair">Staff have the PC open, with or without a player's session running.</param>
    /// <param name="isIdle">Locked, nobody is typing the password, and no update or copying of games is running.</param>
    /// <param name="pauseBlocking">CTime itself is installing something (Visual C++, DirectX).</param>
    public void Tick(bool inRepair, bool isIdle, bool pauseBlocking)
    {
        if (IsRestarting)
            return;

        inRepair |= IsReturning;
        try
        {
            var shellValue = ReadShellValue();
            var shellIsOurs = ShellCommand.IsOurs(shellValue, ShellExe);
            var desktopOpen = TopWindows.IsDesktopOpen();

            if (!pauseBlocking && GameScreenPlan.IsBlocking(_wanted, shellIsOurs, desktopOpen, _gaveUp, inRepair))
                _blocker.CheckInBackground(CurrentRules(), closeFolderWindows: !desktopOpen);

            if (inRepair)
            {
                _idle.Reset();
                FinishOpeningDesktop(desktopOpen);
                return;
            }

            _openingDesktop = null;
            Follow(shellValue, shellIsOurs, desktopOpen, isIdle);
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreen.Tick", ex);
        }
    }

    // ---- on, off, and keeping it alive ----

    private void Follow(string? shellValue, bool shellIsOurs, bool desktopOpen, bool isIdle)
    {
        if (!isIdle)
            _idle.Reset();
        else if (!_idle.IsRunning)
            _idle.Restart();

        var running = GameScreenSignal.IsRunning();
        if (running || desktopOpen)
            _missing.Reset();
        else if (!_missing.IsRunning)
            _missing.Restart();

        if (running && !desktopOpen && shellIsOurs)
            ForgetRestarts(); // it works on this PC

        var now = DateTime.UtcNow;
        _starts.RemoveAll(start => now - start > RecentStart);

        var step = GameScreenPlan.Decide(new GameScreenFacts
        {
            Wanted = _wanted,
            ShellIsOurs = shellIsOurs,
            ShellIsForeign = ShellCommand.IsForeign(shellValue),
            ProgramExists = File.Exists(ShellExe),
            Running = running,
            DesktopOpen = desktopOpen,
            GaveUp = _gaveUp,
            IdleLocked = _idle.Elapsed >= (_desktopFromRepair ? IdleBeforeRestartAfterRepair : IdleBeforeRestart) && _clientRunning.Elapsed >= RunningBeforeRestart,
            SecondsMissing = (int)_missing.Elapsed.TotalSeconds,
            RecentStarts = _starts.Count,
            RestartsWithoutSuccess = _restarts?.Count ?? 0,
            SinceLastRestart = _restarts is { } last ? now - last.LastUtc : null,
        });

        switch (step)
        {
            case GameScreenStep.SetShell:
                ShellValue.Set(ShellExe);
                Log("Turned on. It shows after the next restart, which comes when the PC is locked and idle.");
                break;

            case GameScreenStep.ClearShell:
                ShellValue.Clear();
                Log("Turned off. The normal desktop comes back with the next restart.");
                break;

            case GameScreenStep.Restart:
                // Written first: if that fails the PC is not restarted, because the loop protection would not know about it.
                _restarts = new GameScreenRestarts((_restarts?.Count ?? 0) + 1, now);
                WriteFile(RestartsFile, _restarts.Value.Format());
                Log("Restarting the PC (it is locked and idle).");
                Restart();
                break;

            case GameScreenStep.StartGameScreen:
                _starts.Add(now);
                _missing.Restart();
                Log("The game screen is not running, starting it again.");
                NormalRights.StartInBackground(ShellExe);
                break;

            case GameScreenStep.GiveUp:
                GiveUp(desktopOpen);
                break;
        }
    }

    private void GiveUp(bool desktopOpen)
    {
        ShellValue.Clear(); // the most important part first
        _gaveUp = true;
        Log("GAVE UP: the game screen does not work on this PC. It keeps the normal Windows desktop until the client is updated, "
            + "or its \"Game screen\" tick is turned off and on again.");

        if (!desktopOpen)
            NormalRights.StartInBackground(ExplorerExe);

        WriteFile(FailedFile, MachineIdentity.GetClientVersion()); // last: a full disk must not keep the desktop away
    }

    private void ForgetRestarts()
    {
        if (_restarts is null)
            return;

        _restarts = null;
        DeleteFile(RestartsFile);
    }

    // ---- repair: the real Windows desktop ----

    /// <summary>
    /// Staff opened the PC. On a PC without the game screen this does nothing: its desktop is already there. Also right after the
    /// tick was turned off, when the game screen is still what the PC shows.
    /// </summary>
    public void OpenDesktop()
    {
        if (TopWindows.IsDesktopOpen())
            return; // a normal PC, or the desktop is still open from before
        if (!LimitsPlayers)
            return; // a normal PC whose explorer is just not there: not ours to repair

        try
        {
            // explorer.exe becomes the desktop only when it is the shell in the registry; otherwise it opens just a folder window.
            ShellValue.Clear();
        }
        catch (Exception ex)
        {
            ClientLog.Error("GameScreen.OpenDesktop", ex);
        }

        if (!_desktopFromRepair)
            _repairStartedUtc = DateTime.UtcNow;
        _desktopFromRepair = true;
        _openingDesktop = Stopwatch.StartNew();
        _startedExplorerOurselves = !GameScreenSignal.AskForDesktop();
        if (_startedExplorerOurselves)
            NormalRights.StartInBackground(ExplorerExe);
    }

    private void FinishOpeningDesktop(bool desktopOpen)
    {
        if (_openingDesktop is null)
            return;

        if (!desktopOpen && !_startedExplorerOurselves && _openingDesktop.Elapsed > TimeSpan.FromSeconds(25))
        {
            Log("The game screen could not open the Windows desktop; starting explorer from the client.");
            _startedExplorerOurselves = true;
            NormalRights.StartInBackground(ExplorerExe);
        }

        if (!desktopOpen && _openingDesktop.Elapsed < TimeSpan.FromSeconds(60))
            return;

        // The desktop is there (or will not come). From now on a restart, also after a power cut, brings the game screen back.
        _openingDesktop = null;
        PutShellBack();
    }

    /// <summary>The desktop is being closed and the game screen brought back.</summary>
    public bool IsReturning => _returning is { IsCompleted: false };

    /// <summary>
    /// Ends a repair that opened the Windows desktop, without restarting the PC: the desktop is asked to close and the game screen
    /// starts again. Games that are running stay open. False when that did not work - then only a restart helps
    /// (<see cref="RestartIntoGameScreen"/>). Asking again while it is busy gives the same answer.
    /// </summary>
    public Task<bool> ReturnAsync()
    {
        if (!IsReturning)
            _returning = ReturnOnceAsync();
        return _returning!;
    }

    private async Task<bool> ReturnOnceAsync()
    {
        try
        {
            // A desktop that is still opening would appear a moment after we "closed" it.
            await WaitForAsync(() => _openingDesktop is null, TimeSpan.FromSeconds(65));

            PutShellBack(); // first: if anything goes wrong from here on, a restart brings the game screen back
            FollowDesktop(); // staff may have installed a game
            await Task.Run(() => RepairPrograms.Close(_repairStartedUtc));
            await WindowsDesktop.AskToCloseAsync();

            if (TopWindows.IsDesktopOpen())
                return Failed("the Windows desktop did not close");

            if (!GameScreenSignal.IsRunning())
                NormalRights.StartInBackground(ShellExe);
            if (!await WaitForAsync(GameScreenSignal.IsRunning, TimeSpan.FromSeconds(20)))
                return Failed("the game screen did not start");

            await Task.Delay(TimeSpan.FromSeconds(3));
            if (TopWindows.IsDesktopOpen())
                return Failed("Windows opened its desktop again by itself");

            _desktopFromRepair = false;
            _missing.Reset();
            Log("Repair closed without a restart.");
            return true;
        }
        catch (Exception ex)
        {
            ClientLog.Error("GameScreen.ReturnAsync", ex);
            return false;
        }

        static bool Failed(string reason)
        {
            Log($"Could not close the repair without a restart: {reason}.");
            return false;
        }
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan atMost)
    {
        var waiting = Stopwatch.StartNew();
        while (!condition())
        {
            if (waiting.Elapsed > atMost)
                return false;
            await Task.Delay(200);
        }
        return true;
    }

    /// <summary>The way back when <see cref="ReturnAsync"/> did not work.</summary>
    public void RestartIntoGameScreen()
    {
        PutShellBack();
        Restart();
    }

    private void PutShellBack()
    {
        try
        {
            if (_wanted != false && !_gaveUp && File.Exists(ShellExe) && !ShellCommand.IsForeign(ReadShellValue()))
                ShellValue.Set(ShellExe);
        }
        catch (Exception ex)
        {
            ClientLog.Error("GameScreen.PutShellBack", ex);
        }
    }

    private void Restart()
    {
        PowerControl.ForceRestart();
        _restarting = Stopwatch.StartNew();
    }

    // ---- which programs are allowed ----

    /// <summary>The rules for this PC, made again when staff chose other games, the admin changed the list, or a USB stick came or went.</summary>
    public ProgramRules CurrentRules()
    {
        var usbDrives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable).Select(d => d.Name).ToList();
        var madeFrom = (GameScreenStore.LastWriteUtc, string.Join(' ', usbDrives));

        if (_rules is null || madeFrom != _rulesMadeFrom)
        {
            var config = GameScreenStore.Load();
            var allowed = config.Games.Select(ShortcutTarget.ProgramOf).OfType<string>().Append(ShellExe);
            _rules = new ProgramRules(config.BlockedProgramsCsv, PlayerFolders().Concat(usbDrives), allowed);
            _rulesMadeFrom = madeFrom;
        }

        return _rules;
    }

    /// <summary>As long as staff have not chosen games, the game screen shows the ones with a shortcut on the desktop.</summary>
    private void FollowDesktop()
    {
        if (GameScreenStore.Load().IsChosenByStaff)
            return;

        try
        {
            var games = GameScanner.OnDesktop(CurrentRules());
            GameScreenStore.Update(config =>
            {
                config.Games = games;
                config.GamesFromDesktop = true;
            });
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreen.FollowDesktop", ex);
        }
    }

    private static IEnumerable<string> PlayerFolders()
    {
        using var folders = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var all = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
            Path.Combine(profile, "Downloads"),
            // Downloads may have been moved to another disk; .NET has no name for that folder, Windows calls it this.
            folders?.GetValue("{374DE290-123F-4565-9164-39C4925E476B}") as string ?? "",
        };

        // A folder moved to a whole disk ("D:\") would block every game on it.
        return all.Where(folder => WindowsPath.Normalize(folder).Length > 2);
    }

    // ---- small helpers ----

    private static string? ReadShellValue()
    {
        try
        {
            return ShellValue.Read();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreen.ReadShellValue", ex);
            return null;
        }
    }

    private static void Log(string message) => ClientLog.Info("GameScreen", message);

    private static string? ReadFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreen.ReadFile", ex);
            return null;
        }
    }

    private static void WriteFile(string path, string text)
    {
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(path, text);
    }

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("GameScreen.DeleteFile", ex);
        }
    }
}
