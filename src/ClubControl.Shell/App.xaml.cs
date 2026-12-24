using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ClubControl.Client.Native;
using ClubControl.Client.Services;
using ClubControl.Shared;
using ClubControl.Shell.Native;
using ClubControl.Shell.Resources;
using ClubControl.Shell.Services;
using ClubControl.Shell.Windows;
using Microsoft.Win32;

namespace ClubControl.Shell;

/// <summary>
/// The game screen (SPEC 7d). Windows starts this program at logon instead of explorer.exe on PCs where the admin ticked
/// "Game screen". It runs with the player's normal rights, so the games it starts do too. The lock screen, the blocking of programs
/// and the restarts are the client's job; the client also starts this program again if it is gone.
/// </summary>
public partial class App : Application
{
    private readonly List<DesktopWindow> _desktops = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private BarWindow? _bar;
    private WinDKey? _winD;
    private List<IntPtr> _minimizedByWinD = new();
    private EventWaitHandle? _openDesktopSignal;
    private Stopwatch? _openingDesktop;
    private DateTime _configWritten;
    private readonly WebWindowProcess _webWindow = new();

    /// <summary>The exit code after which Windows does not start its shell again.</summary>
    private const int EndedOnPurpose = 1;

    public App()
    {
        ClientLog.FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClubControl", "game-screen-log.txt");

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                ClientLog.Error("AppDomain.UnhandledException", ex);
        };
        DispatcherUnhandledException += (_, args) =>
        {
            // Without this program the player has a black screen, so an error in one button must not end it.
            ClientLog.ErrorThrottled("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (e.Args.Contains(WebWindowProcess.Argument))
        {
            WebWindow.RunAsProgram();
            return;
        }

        // Windows starts its shell again when it is gone. Not wanted while the real desktop is open (a repair), while the client's
        // files are being replaced, or when a copy is already running.
        _openDesktopSignal = TopWindows.IsDesktopOpen() || IsClientUpdateRunning() ? null : GameScreenSignal.Create();
        if (_openDesktopSignal is null)
        {
            Shutdown(EndedOnPurpose);
            return;
        }

        try
        {
            ScreenLayout.HideMinimizedWindows();
            OpenWindows();
        }
        catch (Exception ex)
        {
            // Better no program than one that runs without a window: the client only sees that it is gone and starts it again.
            ClientLog.Error("App.OnStartup", ex);
            Environment.Exit(1);
        }

        SessionEnding += (_, _) => CloseWindows();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(OpenWindows);
        ThreadPool.RegisterWaitForSingleObject(_openDesktopSignal, (_, _) => Dispatcher.BeginInvoke(OpenWindowsDesktop), null, Timeout.Infinite, false);

        _tick.Tick += (_, _) => OnTick();
        _tick.Start();
        _winD = WinDKey.TryRegister(OnWinD);

        Task.Run(LogonPrograms.StartOnce);
        Task.Run(() => WebWindowPipe.ListenAsync(page => Dispatcher.BeginInvoke(() => OpenWebPage(page))));
    }

    /// <summary>
    /// Shows a page in the web window: the client closed a browser that a program had started for it, or the player chose a link to
    /// FACEIT. Not behind the lock screen, where nobody asked for it.
    /// </summary>
    public void OpenWebPage(string page)
    {
        if (!TopWindows.IsLockScreenUp())
            _webWindow.Show(page);
    }

    /// <summary>
    /// The update script holds the client's single-instance mutex while no client runs (see ClientUpdateScript). The new client
    /// starts this program again when the files are in place.
    /// </summary>
    private static bool IsClientUpdateRunning()
    {
        if (Process.GetProcessesByName("ClubControl.Client").Length > 0)
            return false;

        try
        {
            if (!Mutex.TryOpenExisting(ClientUpdateScript.ClientSingleInstanceMutexName, out var mutex))
                return false;

            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // it exists, but belongs to a program with more rights - which is what the update script is
        }
    }

    /// <summary>One window per monitor (the games are on the main one) and the bar. Called again when monitors or the resolution change.</summary>
    private void OpenWindows()
    {
        CloseWindows();

        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var window = new DesktopWindow(screen.Bounds, screen.Primary);
            window.LightChanged += color => OnLightChanged(window, color);
            window.Show();
            _desktops.Add(window);
        }

        _bar = new BarWindow();
        _bar.Show();
        _bar.Refresh(); // hides it at once when a game changed the resolution

        LoadConfig();
    }

    /// <summary>The bar and the other monitors follow the colour of the game that is selected on the main one.</summary>
    private void OnLightChanged(DesktopWindow source, Color color)
    {
        Resources["LightBrush"] = new SolidColorBrush(color);
        foreach (var window in _desktops)
        {
            if (window != source)
                window.Light(color, x: null, animate: true);
        }
    }

    private void CloseWindows()
    {
        foreach (var window in _desktops)
            window.CloseForReal();
        _desktops.Clear();

        _bar?.Close();
        _bar = null;
    }

    private void OnTick()
    {
        if (GameScreenStore.LastWriteUtc != _configWritten)
            LoadConfig();

        if (_bar?.Refresh() == false)
        {
            foreach (var window in _desktops)
                window.StopMotion();
        }
        if (_webWindow.IsOpen && TopWindows.IsLockScreenUp())
            _webWindow.Close(); // the next player must not find somebody's account in it
        CheckWindowsDesktop();
    }

    private void LoadConfig()
    {
        _configWritten = GameScreenStore.LastWriteUtc;
        var config = GameScreenStore.Load();
        Strings.Apply(config.Language);

        foreach (var window in _desktops)
            window.Render(config);
        _bar?.ApplyLanguage();
    }

    /// <summary>Like on the Windows desktop: minimises everything, and the next press brings it back. The games keep running.</summary>
    private void OnWinD()
    {
        if (TopWindows.IsLockScreenUp())
            return;

        var minimized = Native.OpenWindows.MinimizeAll(); // "OpenWindows" alone is the method above
        if (minimized.Count == 0)
        {
            Native.OpenWindows.Restore(_minimizedByWinD);
            _minimizedByWinD.Clear();
            return;
        }

        _minimizedByWinD = minimized;
        _desktops.Find(window => window.ShowsGames)?.Activate(); // the keyboard leaves the game
    }

    // ---- repair: the client asks for the real Windows desktop ----

    private void OpenWindowsDesktop()
    {
        if (_openingDesktop is not null)
            return;

        ShowMessage(Strings.Get("OpeningDesktop"));
        _openingDesktop = Stopwatch.StartNew();
        _winD?.Dispose(); // explorer.exe wants the key for itself when it starts
        _winD = null;

        // The client has already removed the Shell value, so explorer.exe starts as the whole desktop and not as a folder window.
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false })?.Dispose();
    }

    /// <summary>The game screen stays until the desktop is really there - closing it first was the black screen of the old launcher.</summary>
    private void CheckWindowsDesktop()
    {
        if (TopWindows.IsDesktopOpen())
        {
            CloseWindows();
            Shutdown(EndedOnPurpose);
        }
        else if (_openingDesktop is { } since && since.Elapsed > TimeSpan.FromSeconds(60))
        {
            _openingDesktop = null;
            _winD = WinDKey.TryRegister(OnWinD);
            ShowMessage(Strings.Get("DesktopFailed"));
        }
    }

    private void ShowMessage(string text)
    {
        foreach (var window in _desktops)
            window.ShowMessage(text);
    }
}
