using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ClubControl.Client.Native;
using ClubControl.Client.Resources;
using ClubControl.Client.Windows;
using ClubControl.Shared;
using ClubControl.Shared.Dto;
using ClubControl.Shared.Games;
using Microsoft.AspNetCore.SignalR.Client;

namespace ClubControl.Client.Services;

/// <summary>
/// The client's state machine (SPEC section 4). Owns the lock windows, the timer window, the
/// key-blocking hook, and the unlock-hotkey prompt. Everything here reacts to commands from the
/// server; it never computes money or decides when a session ends - the server is the only
/// source of truth for that (see CLAUDE.md). The one thing it does on its own is let staff unlock
/// a locked PC with a password (Ctrl+Shift+F12) and lock it again with the same keys, connected to the server or not.
/// </summary>
public class AppController
{
    private ServerConnection? _connection;

    private readonly List<LockWindow> _lockWindows = new();
    private TimerWindow? _timerWindow;
    private ToastWindow? _toastWindow;
    private NativeKeyboardHook? _blockingHook;
    private SessionHotkey? _sessionHotkey;

    private PcState _state = PcState.Locked;
    private LockInfo? _lastLockInfo;
    private int? _pcNumber; // kept while the server has not sent a new lock yet, so the number on the lock screen does not blink
    private ClientSettingsDto _settings = new();

    private SessionType _sessionType;
    private int _sessionBaselineRemaining;
    private int _sessionBaselineElapsed;
    private int _sessionCurrentCostUzs;
    private int _sessionMaxPaymentUzs;
    private int _sessionClosedCostUzs;
    private int _sessionBaselineOpenElapsed;
    private int _sessionPricePerHourUzs;
    private int _sessionMinPaymentUzs;
    private readonly Stopwatch _sessionStopwatch = new();
    private bool _warnedMinutes1;
    private bool _warnedMinutes2;
    private bool _warnedCost;

    private readonly DispatcherTimer _tickTimer;

    // Staff unlock (SPEC section 4): the hash is cached on disk so it works with no server, e.g.
    // right after a reboot. The server sends the current one with every ApplySettings.
    private string? _unlockPasswordHash = UnlockPasswordStore.Load();
    private UnlockWindow? _unlockWindow;

    // What staff did here (opened / closed the repair), oldest first, until the server has heard it - it may be unreachable now.
    private readonly Queue<string> _repairReports = new();
    private bool _sendingRepairReports;
    private readonly HotkeyRepeatFilter _hotkeyFilter = new();

    // The game screen instead of the Windows desktop (SPEC 7d); does nothing on a PC that does not have it.
    private readonly GameScreen _gameScreen = new();

    // Copies games from and to other PCs and installs Visual C++ / DirectX while nobody uses this PC (SPEC 7e).
    private readonly GamePc _gamePc = new();
    public GameWorker Games { get; }
    private ChooseGamesWindow? _chooseGamesWindow;
    private ConfirmWindow? _confirmWindow;

    // Staff opened the PC for repair while a player's session is running. The state stays that session: its time and price go on
    // exactly as if nothing had happened.
    private bool _repairDuringSession;

    // A player's session that waits behind the lock screen until the Windows desktop from a repair is gone.
    private (ClientCommand Command, Stopwatch Since)? _waitingPlayer;
    private DateTime _lastClosedNoticeUtc;

    // Saves electricity: an idle PC - locked, waiting for the next customer, nobody mid-payment -
    // shuts itself down after this long. Never runs for LimitReached (someone is still there about
    // to pay) or while in a session. See Setting.AutoShutdownAfterMinutes on the server.
    private readonly DispatcherTimer _autoShutdownTimer;

    // A lost connection also locks a PC in repair, and staff may have an installation running there: it must not switch itself off then.
    private static readonly TimeSpan NoShutdownAfterRepair = TimeSpan.FromMinutes(15);
    private readonly Stopwatch _sinceRepair = new();

    public AppController()
    {
        Strings.Apply(_settings.LockScreenLanguage);

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tickTimer.Tick += (_, _) => OnTick();

        _autoShutdownTimer = new DispatcherTimer();
        _autoShutdownTimer.Tick += (_, _) => OnAutoShutdownElapsed();

        Games = new GameWorker(_gamePc);
        _gamePc.ShortcutsPlaced += paths => Application.Current.Dispatcher.BeginInvoke(() => _gameScreen.AddGames(paths));

        _gameScreen.ProgramClosed += name => Application.Current.Dispatcher.BeginInvoke(() => ShowProgramClosed(name));
    }

    /// <summary>Locks the PC immediately, with or without a server.</summary>
    public void Start()
    {
        EnterLocked(null);
        _tickTimer.Start();
        UpdateAutoShutdownTimer();
        Task.Run(CleanUpGames);
    }

    public void AttachConnection(ServerConnection connection)
    {
        _connection = connection;
        _gamePc.ServerUrl = $"http://{connection.ServerIp}:{connection.Port}";
        _connection.CommandReceived += command => Application.Current.Dispatcher.Invoke(() => Handle(command));
        _connection.StateChanged += state => Application.Current.Dispatcher.Invoke(() => OnConnectionStateChanged(state));
    }

    // ---- commands from the server ----

    private void Handle(ClientCommand command)
    {
        if (_gameScreen.IsRestarting)
            return; // the server sends it all again when this PC is back

        // A player is about to use this PC, but the whole Windows desktop is still open from a repair. That goes away first,
        // behind the lock screen.
        if (_gameScreen.NeedsReturnAfterRepair && GameScreenPlan.ClosesDesktopBefore(command.Type, _repairDuringSession))
        {
            LockAndReturn(command);
            return;
        }

        // A manual unlock lasts until the server sends a command that changes what the PC is
        // doing (Lock, Unlock, session...). ApplySettings does not, so it leaves the unlock alone.
        switch (command.Type)
        {
            case CommandType.Lock:
                // The session was ended while this PC had no connection, so it never heard "EndSession": do now what belongs to that.
                if ((InSession || _state == PcState.LimitReached) && command.Lock?.LimitReached != true)
                    EndSession();
                EnterLocked(command.Lock);
                break;
            case CommandType.Unlock:
                EnterUnlockedIdle();
                break;
            case CommandType.StartSession:
                EnterSession(command.Session, isNewSession: true);
                break;
            case CommandType.UpdateSession:
                EnterSession(command.Session, isNewSession: false);
                break;
            case CommandType.EndSession:
                EndSession();
                break;
            case CommandType.Shutdown:
                PowerControl.Shutdown();
                break;
            case CommandType.Restart:
                PowerControl.Restart();
                break;
            case CommandType.UpdateClient:
                if (_connection is not null)
                    _ = ClientUpdater.ApplyUpdateAsync(_connection.ServerIp, _connection.Port, command);
                break;
            case CommandType.ApplySettings:
                if (command.Settings is not null)
                {
                    _settings = command.Settings;
                    Strings.Apply(_settings.LockScreenLanguage);

                    if (_settings.UnlockPasswordHash != _unlockPasswordHash)
                    {
                        _unlockPasswordHash = _settings.UnlockPasswordHash;
                        UnlockPasswordStore.Save(_unlockPasswordHash);
                    }

                    _gameScreen.ApplySettings(_settings);
                    UpdateHook(); // the game screen may have been turned on or off during a session
                }
                RefreshLockWindows();
                break;
        }

        UpdateGameWork(); // a player must not wait for the next second
        UpdateAutoShutdownTimer();
    }

    private void EnterLocked(LockInfo? info)
    {
        if (InRepair)
            _sinceRepair.Restart();

        // The next player starts with the club's mouse settings. Not at the cost limit: the same player may go on after paying.
        if (_gameScreen.IsUsed && info?.LimitReached != true && _state != PcState.Locked)
            MouseSettings.ResetToSaved();

        if (InSession)
            CloseUnlockPrompt(); // opened over a session that is over now; one opened on the lock screen stays
        _repairDuringSession = false;
        _waitingPlayer = null;

        _state = info?.LimitReached == true ? PcState.LimitReached : PcState.Locked;
        _lastLockInfo = info;
        if (info is not null)
        {
            _pcNumber = info.PcNumber;
            _gameScreen.SetPcNumber(info.PcNumber);
        }

        CloseRepairWindows();
        HideTimerWindow();
        ShowLockWindows();
        UpdateHook();
        UpdateAutoShutdownTimer(); // a lock the client made by itself (session ended while the server is down) must arm it too
    }

    private void EnterUnlockedIdle()
    {
        _state = PcState.Free;
        _repairDuringSession = false;

        CloseUnlockPrompt();
        CloseRepairWindows();
        HideLockWindows();
        HideTimerWindow();
        UpdateHook();
    }

    private void EnterSession(SessionInfo? info, bool isNewSession)
    {
        if (info is null)
            return;

        // This PC locked itself at the cost limit while the server was unreachable. The update the
        // server sends on reconnect already shows the capped cost - stay locked until the server's
        // own Lock arrives, instead of opening the PC for the second or two before it does.
        if (!isNewSession && _state == PcState.LimitReached &&
            info.MaxPaymentUzs > 0 && info.CurrentCostUzs >= info.MaxPaymentUzs)
            return;

        // The server repeats a running session again and again. That must not disturb staff who are typing the password or are in
        // the middle of a repair; only another session ends it.
        var sameSession = !isNewSession && InSession;

        _state = info.Type == SessionType.Prepay ? PcState.PrepaySession : PcState.PostpaySession;

        _sessionType = info.Type;
        _sessionBaselineRemaining = info.RemainingSeconds;
        _sessionBaselineElapsed = info.ElapsedSeconds;
        _sessionCurrentCostUzs = info.CurrentCostUzs;
        _sessionMaxPaymentUzs = info.MaxPaymentUzs;
        _sessionClosedCostUzs = info.ClosedSegmentsCostUzs;
        _sessionBaselineOpenElapsed = info.OpenSegmentElapsedSeconds;
        _sessionPricePerHourUzs = info.PricePerHourUzs;
        _sessionMinPaymentUzs = info.MinPaymentUzs;
        _sessionStopwatch.Restart();

        if (!sameSession)
        {
            _warnedMinutes1 = false;
            _warnedMinutes2 = false;
            _warnedCost = false;
            _repairDuringSession = false;
            CloseUnlockPrompt();
            CloseRepairWindows();
        }

        HideLockWindows();
        UpdateHook();
        ShowTimerWindow();
        ShowRepairBadge(); // the timer window may still be up from a manual unlock
        RenderTimer();
    }

    private void EndSession()
    {
        switch (_settings.AfterSessionAction)
        {
            case AfterSessionAction.Restart:
                PowerControl.Restart();
                break;
            case AfterSessionAction.Shutdown:
                PowerControl.Shutdown();
                break;
            default:
                ProcessCloser.CloseAll(_settings.ProcessListCsv);
                break;
        }

        EnterLocked(null);
    }

    // ---- local countdown/elapsed between server updates ----

    private int _ticksSinceHookRefresh;

    private void OnTick()
    {
        if (InSession)
            RenderTimer();

        FitLockWindowsToScreens();
        UpdateGameWork();
        _gameScreen.Tick(InRepair, isIdle: _state == PcState.Locked && _unlockWindow is null && !ClientUpdater.IsRunning && !Games.IsBusy,
            pauseBlocking: Games.IsInstalling);

        // Windows silently removes a low-level keyboard hook whose thread answered too slowly, and nothing tells us.
        // While locked the hook is what blocks Win / Alt+Tab, so it is put in again about every 30 seconds.
        if (++_ticksSinceHookRefresh >= 30)
        {
            _ticksSinceHookRefresh = 0;
            RefreshHook();
        }
    }

    private void RefreshHook()
    {
        if (_blockingHook is null)
            return;

        try
        {
            _blockingHook.Uninstall();
            _blockingHook.Install();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("AppController.RefreshHook", ex); // the next refresh tries again
        }
    }

    private void RenderTimer()
    {
        if (_timerWindow is null)
            return;

        var elapsedSinceSync = (int)_sessionStopwatch.Elapsed.TotalSeconds;

        if (_sessionType == SessionType.Prepay)
        {
            var remaining = Math.Max(0, _sessionBaselineRemaining - elapsedSinceSync);
            _timerWindow.ShowSession(_sessionType, remaining, 0, 0);

            // Normally the server ends the session (a second or two later). With no server to do it,
            // the PC must not stay open past the paid time - end it the same way the server would.
            if (remaining == 0 && !IsServerReachable)
            {
                EndSession();
                return;
            }

            CheckMinuteWarnings(remaining);
        }
        else
        {
            var elapsed = _sessionBaselineElapsed + elapsedSinceSync;
            var cost = EstimatePostpayCost(elapsedSinceSync);
            _timerWindow.ShowSession(_sessionType, 0, elapsed, cost);

            // Same rule as the server at the tariff maximum (SPEC section 5): lock and wait for the admin.
            if (_sessionMaxPaymentUzs > 0 && cost >= _sessionMaxPaymentUzs && !IsServerReachable)
            {
                LockAtCostLimit();
                return;
            }

            CheckCostWarning(cost);
        }
    }

    private bool IsServerReachable => _connection?.State == HubConnectionState.Connected;

    /// <summary>
    /// The postpay cost right now, extrapolated from the server's last update with the shared billing
    /// math so it matches what the server will charge. Falls back to the server's number when no
    /// price was sent (free sessions).
    /// </summary>
    private int EstimatePostpayCost(int secondsSinceSync)
    {
        if (_sessionPricePerHourUzs <= 0)
            return _sessionCurrentCostUzs;

        var cost = BillingCalculator.PostpayCostWithOpenSegment(
            _sessionClosedCostUzs, _sessionBaselineOpenElapsed + secondsSinceSync, _sessionPricePerHourUzs, _sessionMinPaymentUzs);

        return _sessionMaxPaymentUzs > 0 ? Math.Min(cost, _sessionMaxPaymentUzs) : cost;
    }

    private void LockAtCostLimit() =>
        EnterLocked(new LockInfo
        {
            LimitReached = true,
            PcNumber = _lastLockInfo?.PcNumber,
            TariffName = _lastLockInfo?.TariffName,
            PricePerHourUzs = _lastLockInfo?.PricePerHourUzs ?? 0
        });

    private void CheckMinuteWarnings(int remainingSeconds)
    {
        if (remainingSeconds <= 0)
            return;

        if (!_warnedMinutes1 && remainingSeconds <= _settings.WarningMinutes1 * 60)
        {
            _warnedMinutes1 = true;
            ShowWarning(Strings.Format("WarningMinutesLeft", _settings.WarningMinutes1));
        }

        if (!_warnedMinutes2 && remainingSeconds <= _settings.WarningMinutes2 * 60)
        {
            _warnedMinutes2 = true;
            ShowWarning(Strings.Format("WarningMinutesLeft", _settings.WarningMinutes2));
        }
    }

    private void CheckCostWarning(int costUzs)
    {
        if (_warnedCost || _sessionMaxPaymentUzs <= 0)
            return;

        if (costUzs >= _sessionMaxPaymentUzs * 0.9)
        {
            _warnedCost = true;
            ShowWarning(Strings.Get("WarningCostApproaching"));
        }
    }

    private void ShowWarning(string message)
    {
        System.Media.SystemSounds.Exclamation.Play();
        ShowNotice(message, isWarning: true);
    }

    private void ShowNotice(string message, bool isWarning = false)
    {
        // At most one on screen at a time - a new one replaces whatever is still showing.
        _toastWindow?.Close();
        _toastWindow = new ToastWindow(message, isWarning);
        _toastWindow.Closed += (_, _) => _toastWindow = null;
        _toastWindow.Show();
    }

    // ---- staff unlock (SPEC section 4): Ctrl+Shift+F12 on a locked PC asks for the unlock password, in Repair it locks again ----
    // On a PC with the game screen it also works during a session: the session goes on, staff only get the Windows desktop.

    private void OnConnectionStateChanged(HubConnectionState state)
    {
        if (state == HubConnectionState.Connected)
            _ = SendRepairReportsAsync();
    }

    private void OnStaffHotkey()
    {
        if (InRepair)
            CloseRepair();
        else
            ShowUnlockPrompt();
    }

    private void ShowUnlockPrompt()
    {
        if ((!IsLocked && !CanRepairDuringSession) || _gameScreen.IsReturning)
            return;

        if (_unlockWindow is not null)
        {
            _unlockWindow.Activate();
            return;
        }

        // The lock windows keep re-asserting topmost every 2 s, which would bury the prompt and
        // steal its focus mid-typing - hold them still while it is open.
        foreach (var window in _lockWindows)
            window.PauseTopmost = true;

        _unlockWindow = new UnlockWindow(_unlockPasswordHash);
        _unlockWindow.Unlocked += ManualUnlock;
        _unlockWindow.Closed += (_, _) =>
        {
            _unlockWindow = null;
            foreach (var window in _lockWindows)
                window.PauseTopmost = false;
            UpdateAutoShutdownTimer();
        };

        UpdateAutoShutdownTimer(); // do not power off while someone is typing the password
        _unlockWindow.Show();
        _unlockWindow.Activate();
    }

    private void CloseUnlockPrompt() => _unlockWindow?.Close();

    /// <summary>
    /// Correct password entered. A locked PC opens for free use (no session, no billing) until the server says otherwise. During a
    /// session only the Windows desktop opens; the session itself is not touched.
    /// </summary>
    private void ManualUnlock()
    {
        if (IsLocked)
            _state = PcState.ManualUnlocked;
        else if (InSession)
            _repairDuringSession = true;
        else
            return;

        CloseUnlockPrompt();
        HideLockWindows();
        UpdateHook();
        ShowTimerWindow();
        ShowRepairBadge();
        UpdateAutoShutdownTimer();

        ReportRepair(HubMethodNames.ReportManualUnlock);

        _gameScreen.OpenDesktop();
        if (_gameScreen.IsUsed)
            ShowChooseGames();
    }

    /// <summary>
    /// Staff are done (the hotkey again), no password needed. A locked PC goes back to the lock screen it was opened from, so a PC
    /// that was waiting for payment shows "Limit reached" again; a session that is running just goes on. With the game screen the
    /// Windows desktop has to close, so that is asked first - staff may have an installation running.
    /// </summary>
    private void CloseRepair()
    {
        if (!InRepair || _gameScreen.IsReturning)
            return;

        if (_gameScreen.NeedsReturnAfterRepair)
            Ask("CloseRepairTitle", "CloseRepairMessage", "CloseRepairOk", ReturnToGameScreen);
        else if (_repairDuringSession)
            EndRepairDuringSession();
        else
            LockAfterRepair();
    }

    private void ReturnToGameScreen()
    {
        CloseRepairWindows();

        if (_repairDuringSession)
            ReturnDuringSession();
        else if (InRepair)
            LockAndReturn(null);
    }

    private void LockAfterRepair()
    {
        EnterLocked(_lastLockInfo);
        ReportRepair(HubMethodNames.ReportRepairEnded);
    }

    private void EndRepairDuringSession()
    {
        _repairDuringSession = false;
        CloseRepairWindows();
        ShowRepairBadge();
        ReportRepair(HubMethodNames.ReportRepairEnded);
    }

    /// <summary>The player's games stay open. Only if the desktop does not close, staff are asked for a restart, which would end them.</summary>
    private async void ReturnDuringSession()
    {
        ShowNotice(Strings.Get("ReturningToGameScreen"));
        var returned = await _gameScreen.ReturnAsync();

        if (!_repairDuringSession)
            return; // the session ended meanwhile and the PC is locked

        if (returned)
            EndRepairDuringSession();
        else
            Ask("RestartTitle", "RestartMessage", "RestartOk", RestartDuringSession);
    }

    private async void RestartDuringSession()
    {
        EnterLocked(_lastLockInfo);

        // The report is lost with the restart, so give it a moment - but never wait for a server that is not there.
        _repairReports.Enqueue(HubMethodNames.ReportRepairEnded);
        await Task.WhenAny(SendRepairReportsAsync(), Task.Delay(TimeSpan.FromSeconds(2)));

        _gameScreen.RestartIntoGameScreen();
    }

    /// <summary>
    /// Lock at once, so nobody uses the open desktop, and bring the game screen back behind the lock screen. If that does not work
    /// the PC restarts, and the server sends the session again when it is back.
    /// </summary>
    /// <param name="player">The session that waits for it, if any.</param>
    private async void LockAndReturn(ClientCommand? player)
    {
        if (InRepair)
            LockAfterRepair();
        else
            EnterLocked(_lastLockInfo);

        if (player is not null)
            _waitingPlayer = (player, Stopwatch.StartNew());

        if (!await _gameScreen.ReturnAsync())
        {
            if (!_gameScreen.IsRestarting)
                _gameScreen.RestartIntoGameScreen();
            return;
        }

        if (_waitingPlayer is not { } waiting)
            return;

        _waitingPlayer = null;
        waiting.Command.Session = waiting.Command.Session?.After((int)waiting.Since.Elapsed.TotalSeconds);
        Handle(waiting.Command);
    }

    private void Ask(string titleKey, string messageKey, string okKey, Action confirmed)
    {
        if (_confirmWindow is not null)
        {
            _confirmWindow.Activate();
            return;
        }

        _confirmWindow = new ConfirmWindow(Strings.Get(titleKey), Strings.Get(messageKey), Strings.Get(okKey));
        _confirmWindow.Confirmed += confirmed;
        _confirmWindow.Closed += (_, _) => _confirmWindow = null;
        _confirmWindow.Show();
        _confirmWindow.Activate();
    }

    private void ShowChooseGames()
    {
        if (_chooseGamesWindow is not null)
            return;

        _chooseGamesWindow = new ChooseGamesWindow(_gameScreen.CurrentRules());
        _chooseGamesWindow.Closed += (_, _) => _chooseGamesWindow = null;
        _chooseGamesWindow.Show();
    }

    private void ShowRepairBadge() =>
        _timerWindow?.SetBadge(!InRepair ? null : Strings.Get(_repairDuringSession ? "SessionRepairBadge" : "ManualUnlockBadge"));

    private void CloseRepairWindows()
    {
        _chooseGamesWindow?.Close();
        _confirmWindow?.Close();
    }

    /// <summary>Tells the player why a program disappeared; at most every 10 seconds, because a browser is many programs.</summary>
    private void ShowProgramClosed(string name)
    {
        if (IsLocked || InRepair || DateTime.UtcNow - _lastClosedNoticeUtc < TimeSpan.FromSeconds(10))
            return;

        _lastClosedNoticeUtc = DateTime.UtcNow;
        ShowWarning(Strings.Format("ProgramNotAllowed", name));
    }

    private void ReportRepair(string hubMethod)
    {
        _repairReports.Enqueue(hubMethod);
        _ = SendRepairReportsAsync();
    }

    /// <summary>
    /// Sends the waiting reports one by one, in the order things happened: "closed" arriving before "opened" would leave a locked
    /// PC shown as Repair. Stops at the first one that does not get through; the rest is sent when the connection returns.
    /// </summary>
    private async Task SendRepairReportsAsync()
    {
        if (_sendingRepairReports || _connection is null)
            return;

        _sendingRepairReports = true;
        try
        {
            while (_repairReports.TryPeek(out var report) && await _connection.SendRepairReportAsync(report))
                _repairReports.Dequeue();
        }
        finally
        {
            _sendingRepairReports = false;
        }
    }

    // ---- copying games, installing helpers ----

    /// <summary>Only while this PC is locked and nobody is at it. Everything stops the moment that changes, and goes on later.</summary>
    private void UpdateGameWork() => Games.SetAllowed(
        _state == PcState.Locked && _unlockWindow is null && _waitingPlayer is null
        && !ClientUpdater.IsRunning && !_gameScreen.IsRestarting && !_gameScreen.IsReturning);

    private static void CleanUpGames()
    {
        foreach (var (_, folder) in GamePc.Folders.All)
        {
            try
            {
                GameReceiver.CleanUp(folder, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                ClientLog.Error("AppController.CleanUpGames", ex);
            }
        }
    }

    // ---- auto-shutdown for idle locked PCs (not LimitReached, not mid-session) ----

    private void UpdateAutoShutdownTimer()
    {
        if (_state == PcState.Locked && _unlockWindow is null && _settings.AutoShutdownAfterMinutes > 0)
        {
            var interval = TimeSpan.FromMinutes(_settings.AutoShutdownAfterMinutes);

            // Only (re)start on a genuinely new lock or a changed interval - an incidental re-entry
            // into the same Locked state (e.g. a resent command) must not keep resetting the clock.
            if (!_autoShutdownTimer.IsEnabled || _autoShutdownTimer.Interval != interval)
            {
                _autoShutdownTimer.Stop();
                _autoShutdownTimer.Interval = interval;
                _autoShutdownTimer.Start();
            }
        }
        else
        {
            _autoShutdownTimer.Stop();
        }
    }

    private void OnAutoShutdownElapsed()
    {
        _autoShutdownTimer.Stop();

        // Not in the middle of an update, while games are being sent, while a player waits for the desktop to close, or just after a
        // repair: the time starts again.
        if (ClientUpdater.IsRunning || Games.IsNeeded || _waitingPlayer is not null || _gameScreen.IsReturning
            || (_sinceRepair.IsRunning && _sinceRepair.Elapsed < NoShutdownAfterRepair))
            UpdateAutoShutdownTimer();
        else if (_state == PcState.Locked)
            PowerControl.Shutdown();
    }

    // ---- windows ----

    private void ShowLockWindows()
    {
        if (_lockWindows.Count == 0)
        {
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var window = new LockWindow(screen.Bounds);
                window.Show();
                _lockWindows.Add(window);
            }
        }

        RefreshLockWindows();
    }

    private void HideLockWindows()
    {
        foreach (var window in _lockWindows)
            window.CloseForReal();

        _lockWindows.Clear();
    }

    /// <summary>
    /// A game that ran in another resolution is closed when its session ends, and Windows changes the resolution back a moment
    /// after the PC was locked: then the lock screen would cover only a part of the monitor. Also for a monitor that is plugged in now.
    /// </summary>
    private void FitLockWindowsToScreens()
    {
        var screens = System.Windows.Forms.Screen.AllScreens.Select(screen => screen.Bounds).ToHashSet();
        if (!IsLocked || screens.Count == 0 || screens.SetEquals(_lockWindows.Select(window => window.Bounds)))
            return;

        // The new ones first, so that nothing is uncovered in between.
        var old = _lockWindows.ToList();
        _lockWindows.Clear();
        ShowLockWindows();
        foreach (var window in old)
            window.CloseForReal();

        if (_unlockWindow is null)
            return;
        foreach (var window in _lockWindows)
            window.PauseTopmost = true;
        _unlockWindow.Activate();
    }

    private void RefreshLockWindows()
    {
        foreach (var window in _lockWindows)
            window.Render(_settings, _lastLockInfo, _pcNumber);
    }

    private void ShowTimerWindow()
    {
        _timerWindow ??= new TimerWindow();
        if (!_timerWindow.IsVisible)
            _timerWindow.Show();
    }

    private void HideTimerWindow()
    {
        _timerWindow?.Close();
        _timerWindow = null;
    }

    // ---- keyboard hook ----

    private bool IsLocked => _state is PcState.Locked or PcState.LimitReached;
    private bool InSession => _state is PcState.PrepaySession or PcState.PostpaySession;
    private bool InRepair => _state == PcState.ManualUnlocked || _repairDuringSession;

    /// <summary>
    /// On a normal PC the player already has all of Windows, so there the keys do nothing during a session. A repair that is open
    /// can always be closed, also when the game screen was turned off meanwhile.
    /// </summary>
    private bool CanRepairDuringSession => InSession && (_repairDuringSession || _gameScreen.LimitsPlayers);

    /// <summary>Runs inside the low-level hook, so it must return fast: the hotkey is handled later, on the UI queue.</summary>
    private bool OnKeyDown(int vkCode)
    {
        if (UnlockHotkey.IsPressed(vkCode))
        {
            OnStaffKeysDown();
            return true;
        }

        // In Repair the hook only listens for the hotkey; staff keep Alt+Tab, the Win key and the rest.
        return IsLocked && BlockedKeys.IsBlockedCombo(vkCode);
    }

    private void OnStaffKeysDown()
    {
        if (_hotkeyFilter.IsNewPress(Environment.TickCount64))
            Application.Current.Dispatcher.BeginInvoke(OnStaffHotkey);
    }

    /// <summary>
    /// Locked and in Repair the keyboard hook listens. During a session Windows watches for the staff keys instead
    /// (<see cref="SessionHotkey"/>); only if it refuses, the hook does it there too.
    /// </summary>
    private void UpdateHook()
    {
        if (CanRepairDuringSession)
        {
            _sessionHotkey ??= SessionHotkey.TryRegister(OnStaffKeysDown);
        }
        else
        {
            _sessionHotkey?.Dispose();
            _sessionHotkey = null;
        }

        var shouldListen = IsLocked || _state == PcState.ManualUnlocked || (CanRepairDuringSession && _sessionHotkey is null);

        if (shouldListen && _blockingHook is null)
        {
            _blockingHook = new NativeKeyboardHook(OnKeyDown);
            _blockingHook.Install();
        }
        else if (!shouldListen && _blockingHook is not null)
        {
            _blockingHook.Uninstall();
            _blockingHook = null;
        }
    }
}
