using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClubControl.Server.Data;
using ClubControl.Server.Data.Models;
using ClubControl.Server.Hubs;
using ClubControl.Server.Native;
using ClubControl.Server.Resources;
using ClubControl.Server.Security;
using ClubControl.Server.Services;
using ClubControl.Server.Services.Games;
using ClubControl.Server.Windows;
using ClubControl.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClubControl.Server;

public partial class App : Application
{
    private WebApplication? _host;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private Mutex? _singleInstanceMutex;

    public IServiceProvider? Services => _host?.Services;

    public App()
    {
        // Safe default before Settings has even been read; OnStartup corrects this to the saved
        // preference once the database is available.
        ThemeManager.Apply(UiTheme.Light);

        // The theme's implicit <Style TargetType="Window"> only matches a plain Window - WPF matches the
        // exact type, so MainWindow, LoginWindow etc. would stay white with black text even in the dark
        // theme. Point every window at that style (as a resource reference, so it follows theme switches).
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
                ((Window)sender).SetResourceReference(FrameworkElement.StyleProperty, typeof(Window))));

        // Same idea for the title bar Windows draws: dark in the dark theme (see TitleBar).
        TitleBar.InstallForAllWindows();

        // An error on a background thread cannot be recovered from by .NET: write it down, say so, and the
        // process ends. Without this it would just vanish with nothing for the admin to see.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            ServerLog.Error("AppDomain.UnhandledException", args.ExceptionObject as Exception ?? new Exception("Unknown error"));
            ShowFatalError(args.ExceptionObject as Exception);
        };

        // A forgotten background task that failed: nothing waits for it, so it is only written down.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ServerLog.Error("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        // An error in the admin window (a screen refresh, a button) must not take the whole server down:
        // the gaming PCs depend on it. Once the server is up it is written to server-log.txt and the
        // admin gets a short notice; before that (a broken start) it still stops with a message.
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            LogUnexpectedError(args.Exception);

            if (!_startedUp)
            {
                ShowFatalError(args.Exception);
                Shutdown();
                return;
            }

            NotifyUnexpectedError();
        };
    }

    private bool _startedUp;
    private readonly System.Collections.Generic.Dictionary<string, DateTime> _lastLogged = new();
    private DateTime _lastNotice = DateTime.MinValue;

    /// <summary>The same error repeating every second (a failing screen refresh) is written once a minute, not 60 times.</summary>
    private void LogUnexpectedError(Exception ex)
    {
        var key = ex.GetType().Name + ": " + ex.Message;
        var now = DateTime.UtcNow;
        if (_lastLogged.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(1))
            return;

        _lastLogged[key] = now;
        ServerLog.Error("DispatcherUnhandledException", ex);
    }

    /// <summary>A balloon from the tray icon (no window to click away), at most once every 10 minutes.</summary>
    private void NotifyUnexpectedError()
    {
        if (_trayIcon is null || DateTime.UtcNow - _lastNotice < TimeSpan.FromMinutes(10))
            return;

        _lastNotice = DateTime.UtcNow;
        _trayIcon.ShowBalloonTip(10_000, "CTime",
            "An unexpected error was written to server-log.txt (in ProgramData\\ClubControl). The server keeps running.",
            System.Windows.Forms.ToolTipIcon.Warning);
    }

    private static void ShowFatalError(Exception? ex) =>
        MessageBox.Show(ex?.ToString() ?? "Unknown error.", "CTime - unexpected error",
            MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>
    /// Looks at club.db before anything opens it. A damaged file is never used or deleted: with the admin's
    /// OK it is moved aside and the newest good backup takes its place. Returns false when the server must not start.
    /// </summary>
    private static bool EnsureHealthyDatabase()
    {
        string? problem;
        try
        {
            problem = DatabaseHealth.Check(DbPaths.DatabasePath);
        }
        catch (Exception ex)
        {
            // Could not even look (locked, no access): not proof of damage. Carry on; the normal start reports a real problem.
            ServerLog.Error("DatabaseHealth.Check", ex);
            return true;
        }

        if (problem is null)
            return true;

        ServerLog.Info("DatabaseHealth", $"club.db is damaged: {problem}");

        var backup = DatabaseHealth.FindNewestGoodBackup(DbPaths.BackupDirectory);
        if (backup is null)
        {
            MessageBox.Show(
                "The database file (club.db) is damaged and there is no good backup to use.\n" +
                "Copy C:\\ProgramData\\ClubControl somewhere safe and ask for help. Nothing was changed.\n\n" +
                "Файл базы данных (club.db) повреждён, а исправной резервной копии нет.\n" +
                "Скопируйте C:\\ProgramData\\ClubControl в надёжное место. Ничего не изменено.\n\n" +
                "Maʼlumotlar bazasi fayli (club.db) shikastlangan va yaroqli zaxira nusxa yoʻq.\n" +
                "C:\\ProgramData\\ClubControl papkasini xavfsiz joyga nusxalang. Hech narsa oʻzgartirilmadi.",
                "CTime", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var backupDate = File.GetLastWriteTime(backup).ToString("dd.MM.yyyy HH:mm");
        var answer = MessageBox.Show(
            $"The database file (club.db) is damaged.\nRestore the newest good backup ({backupDate})? Changes made after it are lost. " +
            "The damaged file is kept, not deleted.\n\n" +
            $"Файл базы данных (club.db) повреждён.\nВосстановить последнюю исправную копию ({backupDate})? Изменения после неё будут потеряны. " +
            "Повреждённый файл сохранится, не удаляется.\n\n" +
            $"Maʼlumotlar bazasi fayli (club.db) shikastlangan.\nEng yangi yaroqli nusxa ({backupDate}) tiklansinmi? Undan keyingi oʻzgarishlar yoʻqoladi. " +
            "Shikastlangan fayl oʻchirilmaydi, saqlanadi.\n\nYes / Да / Ha = restore.   No / Нет / Yoʻq = exit.",
            "CTime", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return false;

        var kept = DatabaseHealth.RestoreFromBackup(DbPaths.DatabasePath, backup);
        ServerLog.Info("DatabaseHealth", $"Restored {backup}; the damaged file was kept as {kept}");
        MessageBox.Show(
            $"Restored from {Path.GetFileName(backup)}.\nThe damaged file was kept as:\n{kept}\n\n" +
            $"Восстановлено из {Path.GetFileName(backup)}.\nПовреждённый файл сохранён как:\n{kept}",
            "CTime", MessageBoxButton.OK, MessageBoxImage.Information);
        return true;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // SPEC section 1: single instance only. A second copy could not bind the same ports and
        // would fail with a raw socket error, so say so plainly and exit. "Global\" makes the
        // check work across Windows user sessions too.
        _singleInstanceMutex = new Mutex(initiallyOwned: true, @"Global\ClubControl.Server", out var isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show(
                "CTime server is already running - look for its icon in the system tray.\n" +
                "CTime сервер уже запущен - найдите его значок в системном трее.",
                "CTime", MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown();
            return;
        }

        // This is a tray app (SPEC section 1): closing the main window only hides it, so closing it
        // must never shut down the whole application on its own.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        Directory.CreateDirectory(DbPaths.DataDirectory);
        _ = ClientUpdateFile.StagePath; // makes sure the folder for the client update zip exists (next to the server, or the old place)

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls($"http://0.0.0.0:{NetworkConstants.SignalRPort}");

        builder.Services.AddDbContext<ClubDbContext>(options =>
            options.UseSqlite(DbPaths.ConnectionString));
        // Detailed SignalR errors (full exception text/stack trace sent to the client) are only
        // safe in development - a stack trace handed to every terminal on the LAN is an
        // information-disclosure risk in production. Unhandled hub exceptions are still logged
        // server-side regardless (ASP.NET Core's default logging providers), just not echoed to
        // the caller.
        builder.Services.AddSignalR(options =>
        {
            options.EnableDetailedErrors = builder.Environment.IsDevelopment();
            // A PC's answer to "Processes" (RemoteProcessService) is about 120 bytes per process: a PC with 300-400 processes
            // is over SignalR's default 32 KB, and a message over the limit closes that PC's connection. 512 KB is room for
            // about 4000 processes; heartbeats and the other messages are far smaller.
            options.MaximumReceiveMessageSize = 512 * 1024;
        });
        builder.Services.AddScoped<SessionService>();
        builder.Services.AddScoped<BarService>();
        builder.Services.AddScoped<BarImportService>();
        builder.Services.AddSingleton<ClientUpdateTracker>();
        builder.Services.AddSingleton<UpdateNotice>();
        builder.Services.AddSingleton<ClientMissingTracker>();
        builder.Services.AddSingleton<AuthRejectionTracker>();
        builder.Services.AddSingleton<HeartbeatTracker>();
        builder.Services.AddScoped<PowerService>();
        builder.Services.AddSingleton<IPcLink, PcLink>();
        builder.Services.AddScoped<RemoteProcessService>();
        builder.Services.AddSingleton<IGameHelperFiles, GameHelperFiles>();
        builder.Services.AddSingleton<GameJobService>();
        builder.Services.AddScoped<ReportsService>();
        builder.Services.AddHostedService<OfflineMonitorService>();
        builder.Services.AddHostedService<ClientMissingMonitorService>();
        builder.Services.AddHostedService<UdpDiscoveryService>();
        builder.Services.AddHostedService<SessionMonitorService>();
        builder.Services.AddHostedService<BackupService>();
        builder.Services.AddHostedService<BarCleanupService>();

        _host = builder.Build();
        _host.MapHub<ClubHub>(NetworkConstants.HubRoute);

        // Plain HTTP download for "Update client" (PowerService.UpdateClientAsync) - see
        // ClientUpdateFile for where the admin stages the build this serves.
        _host.MapGet(NetworkConstants.ClientUpdateRoute, () =>
            File.Exists(ClientUpdateFile.FilePath)
                ? Results.File(ClientUpdateFile.FilePath, "application/zip")
                : Results.NotFound());

        // The Visual C++ / DirectX installers for "Install game helpers", once the server has downloaded them.
        _host.MapGet(NetworkConstants.GameHelpersRoute + "/{name}", (string name) =>
            GameHelperFiles.PathOf(name) is { } path ? Results.File(path, "application/octet-stream") : Results.NotFound());

        if (!EnsureHealthyDatabase())
        {
            Shutdown();
            return;
        }

        using (var scope = _host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
            // Creates the database if it doesn't exist, or upgrades an existing one by applying
            // any migrations it is missing - this is what keeps schema changes from requiring a
            // wipe (see Data/Migrations; add a new migration via the "Add EF Migration" workflow).
            try
            {
                await DatabaseUpgrade.MigrateAsync(db, DbPaths.BackupDirectory);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"The database could not be upgraded.\nБазу данных не удалось обновить.\n\n{ex.Message}",
                    "CTime", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            var setting = await SettingsHelper.GetOrCreateAsync(db);
            await TariffsHelper.EnsureDefaultsAsync(db);

            // How big the tables are: next to the "Slow" lines in server-log.txt this shows whether the lag grows with the data.
            ServerLog.Info("Startup", $"Rows: PCs {await db.Pcs.CountAsync()}, sessions {await db.Sessions.CountAsync()}, " +
                $"segments {await db.SessionSegments.CountAsync()}, event log {await db.EventLogEntries.CountAsync()}, bar sales {await db.BarSales.CountAsync()}");

            Strings.Apply(setting.AdminPanelLanguage);
            ThemeManager.Apply(setting.UiTheme);

            // The server just (re)started, so no client is actually connected yet regardless of
            // what the database says from before the restart.
            await db.Pcs.ExecuteUpdateAsync(set => set.SetProperty(p => p.IsOnline, false));

            var sessionService = scope.ServiceProvider.GetRequiredService<SessionService>();
            await sessionService.RestoreActiveSessionsAsync();
        }

        // Database upgraded and sessions restored: this build is up. "Update server" waits for this file
        // before it keeps the new build (and puts the old one back if it never shows up).
        try
        {
            File.WriteAllText(ServerUpdateRelease.HealthMarkerPath, DateTime.UtcNow.ToString("O"));
        }
        catch (Exception)
        {
            // Only matters during an update, and then the old build is simply restored.
        }

        // Best-effort (SPEC section 1/2): needs no elevation for the Run key, but firewall rules
        // need an elevated process - if this run is not elevated, netsh simply fails and the rules
        // stay missing until an admin runs ClubControl (or install-server.ps1) elevated once.
        AutoStart.Ensure();
        try
        {
            await FirewallSetup.EnsureRulesAsync();
        }
        catch (Exception)
        {
            // Never block startup on firewall setup - see comment above.
        }

        if (!await LogInAsync())
        {
            Shutdown();
            return;
        }

        // The event log starts empty when the server starts (billing records are not in it: sessions and
        // reports are untouched). Done before the host starts, so no client event is lost by it. A later
        // Log out / log in keeps the log, so the next user still sees what happened before.
        using (var scope = _host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
            await db.EventLogEntries.ExecuteDeleteAsync();
            await LogLoggedInAsync(db);
        }

        await _host.StartAsync();

        CreateTrayIcon();
        MainWindow = new MainWindow();
        MainWindow.Show();

        // From here on an unexpected error is logged and the server keeps running (see the handlers in the constructor).
        _startedUp = true;
    }

    /// <summary>
    /// Login prompt on open (admin, or staff once a staff account exists), first-run admin password creation, and the
    /// reset-password file (SPEC section 7). Sets <see cref="CurrentUser"/>.
    /// </summary>
    private async Task<bool> LogInAsync()
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var setting = await SettingsHelper.GetOrCreateAsync(db);

        var resetFilePath = Path.Combine(AppContext.BaseDirectory, "reset-password");
        var resetRequested = File.Exists(resetFilePath);

        var mode = resetRequested ? LoginMode.ResetPassword
            : setting.AdminPasswordHash is null ? LoginMode.CreatePassword
            : LoginMode.Login;

        var login = new LoginWindow(mode, setting.AdminPasswordHash, setting.StaffLogin, setting.StaffPasswordHash);
        if (login.ShowDialog() != true)
            return false;

        if (login.NewPasswordHash is not null)
        {
            setting.AdminPasswordHash = login.NewPasswordHash;
            await db.SaveChangesAsync();
        }

        if (resetRequested)
            File.Delete(resetFilePath);

        CurrentUser.Role = login.Role;
        return true;
    }

    /// <summary>
    /// One line in the event log for each login, so the admin can see when staff were using the panel. Only a note: if the
    /// database is busy the line is lost (written to server-log.txt instead), the login itself still counts.
    /// </summary>
    private static async Task LogLoggedInAsync(ClubDbContext db)
    {
        try
        {
            db.EventLogEntries.Add(new EventLogEntry
            {
                Type = EventType.LoggedIn,
                Message = CurrentUser.IsAdmin ? "Admin logged in" : "Staff logged in"
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            ServerLog.Error("App.LogLoggedInAsync", ex);
        }
    }

    // Set by "Log out" until someone logs in again: the panel then only opens through the login window.
    private bool _loggedOut;
    private LoginWindow? _openLogin;

    /// <summary>
    /// "Log out" in the panel: it hides and the login window asks who is next (admin or staff). The server keeps serving
    /// the gaming PCs the whole time - only the panel is locked.
    /// </summary>
    public async Task LogOutAsync()
    {
        _loggedOut = true;
        MainWindow?.Hide();
        await LogInAgainAsync();
    }

    /// <summary>
    /// Asks for a login after "Log out". On success the panel opens with that user's buttons; on Cancel it stays in the
    /// tray and "Open panel" asks again. Only one login window at a time (the tray can be double-clicked while it is open).
    /// </summary>
    private async Task LogInAgainAsync()
    {
        if (_openLogin is not null)
        {
            _openLogin.Activate();
            return;
        }

        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var setting = await SettingsHelper.GetOrCreateAsync(db);

        var login = new LoginWindow(LoginMode.SwitchUser, setting.AdminPasswordHash, setting.StaffLogin, setting.StaffPasswordHash);
        _openLogin = login;
        bool? result;
        try
        {
            result = login.ShowDialog();
        }
        finally
        {
            _openLogin = null;
        }

        if (result != true)
            return;

        // The panel's buttons follow the new user before it is shown again (a staff login must never see the admin's buttons).
        CurrentUser.Role = login.Role;
        _loggedOut = false;
        (MainWindow as MainWindow)?.ApplyRole();
        ShowMainWindow();

        await LogLoggedInAsync(db);
    }

    /// <summary>Tray "Open panel" / double-click: straight to the panel, or through the login window after "Log out".</summary>
    private async void OpenPanelFromTray()
    {
        if (_loggedOut)
            await LogInAgainAsync();
        else
            ShowMainWindow();
    }

    private void CreateTrayIcon()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open panel", null, (_, _) => OpenPanelFromTray());
        menu.Items.Add("Exit", null, (_, _) => RequestExit());

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            // The exe's own icon (assets/ClubControl.ico); the generic one only if it cannot be read.
            Icon = (Environment.ProcessPath is { } exePath ? System.Drawing.Icon.ExtractAssociatedIcon(exePath) : null)
                   ?? System.Drawing.SystemIcons.Application,
            Text = "CTime",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => OpenPanelFromTray();
    }

    /// <summary>
    /// Live theme switch (Settings > General): swaps the resource dictionary and recreates
    /// MainWindow, since its card borders/backgrounds are set directly in markup (not via an
    /// implicit style) and would not otherwise pick up the new colours without a restart.
    /// </summary>
    public void ApplyThemeAndRefreshWindows(UiTheme theme)
    {
        ThemeManager.Apply(theme);

        var old = MainWindow as MainWindow;
        var wasVisible = old?.IsVisible ?? true;

        MainWindow = new MainWindow();
        if (wasVisible)
            MainWindow.Show();

        old?.CloseForReal();
    }

    private void ShowMainWindow()
    {
        if (MainWindow is null)
            return;

        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    /// <summary>Tray "Exit" requires the admin password (SPEC section 1) - this is the only real way to quit.</summary>
    private async void RequestExit()
    {
        if (await VerifyAdminPasswordAsync(null, LoginMode.VerifyForExit))
            Shutdown();
    }

    /// <summary>Asks for the admin password before something that closes or replaces the server (tray Exit, Update server).</summary>
    public async Task<bool> VerifyAdminPasswordAsync(Window? owner, LoginMode mode)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClubDbContext>();
        var setting = await SettingsHelper.GetOrCreateAsync(db);

        var login = new LoginWindow(mode, setting.AdminPasswordHash);
        if (owner is not null)
            login.Owner = owner;
        return login.ShowDialog() == true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();

        // Waited for here (not awaited in an async void): the process ends when OnExit returns, so an await could let it
        // exit before the hosted services stopped. Run on a worker thread so a service that wants the UI thread to
        // finish cannot deadlock this wait; and never longer than 10 seconds.
        if (_host is not null)
        {
            try
            {
                Task.Run(() => _host.StopAsync()).Wait(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex)
            {
                ServerLog.Error("App.OnExit (host stop)", ex);
            }
        }

        // No ReleaseMutex: it must run on the owning thread, and Windows frees the mutex when the
        // process exits anyway.
        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }
}
