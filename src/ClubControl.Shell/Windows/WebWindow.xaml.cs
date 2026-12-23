using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClubControl.Client.Native;
using ClubControl.Client.Services;
using ClubControl.Shared;
using ClubControl.Shell.Resources;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClubControl.Shell.Windows;

/// <summary>
/// A browser that can only show FACEIT and its logins (<see cref="WebWindowRules"/>): no address bar, no tabs, no downloads, no
/// settings. It remembers nothing: when it is closed, whoever logged in is logged out again. Runs in its own process, see
/// <see cref="Services.WebWindowProcess"/>.
/// </summary>
public partial class WebWindow : Window
{
    private const int MostWindows = 4;

    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClubControl", "WebWindow");

    // Runs in every page before its own code. Choosing a file or printing would open a Windows dialog that shows the whole disk.
    private const string NoFileDialogs = """
        (() => {
          const isFile = e => e instanceof HTMLInputElement && e.type === 'file';
          window.print = () => {};
          for (const name of ['showOpenFilePicker', 'showSaveFilePicker', 'showDirectoryPicker'])
            if (name in window) window[name] = () => Promise.reject(new DOMException('Not allowed', 'NotAllowedError'));
          for (const name of ['click', 'showPicker']) {
            const real = HTMLInputElement.prototype[name];
            if (real) HTMLInputElement.prototype[name] = function () { if (!isFile(this)) return real.apply(this, arguments); };
          }
          const watch = part => part.addEventListener('click', e => { if (isFile(e.composedPath()[0])) e.preventDefault(); }, true);
          watch(window);
          const attach = Element.prototype.attachShadow; // parts of a page that are hidden from the rest of it
          Element.prototype.attachShadow = function () { const part = attach.apply(this, arguments); watch(part); return part; };
        })();
        """;

    private static CoreWebView2Environment? _environment;

    private readonly bool _isPopup;
    private readonly WebView2 _view = new()
    {
        AllowExternalDrop = false,
        DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x11, 0x12, 0x17),
    };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private Task<CoreWebView2>? _starting;

    /// <param name="isPopup">A small window that a page opened, for example "Sign in through Steam".</param>
    private WebWindow(bool isPopup)
    {
        InitializeComponent();
        _isPopup = isPopup;

        // The buttons are as large as on the bar below it (PlayerScreen).
        var scale = PlayerScreen.Scale(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        Header.LayoutTransform = new ScaleTransform(scale, scale);
        BackButton.ToolTip = Strings.Get("WebBack");
        ReloadButton.ToolTip = Strings.Get("WebReload");

        // Everything above the bar. Not maximised: a window without a frame would then cover the bar too.
        var area = SystemParameters.WorkArea;
        Width = isPopup ? Math.Min(area.Width, 980) : area.Width;
        Height = isPopup ? Math.Min(area.Height, 800) : area.Height;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;

        Page.Children.Add(_view);
        _noticeTimer.Tick += (_, _) => ShowNotice("");
        Closed += (_, _) =>
        {
            _noticeTimer.Stop();
            _view.Dispose();
        };
    }

    // ---- as a program of its own ----

    /// <summary>Called instead of opening the game screen. Every line of the standard input is a page to show; its end is the end.</summary>
    public static void RunAsProgram()
    {
        Thread.CurrentThread.Name = TopWindows.WebWindowThread; // before the first window, see TopWindows
        Strings.Apply(GameScreenStore.Load().Language);

        WebWindow? window = null;
        var ui = Application.Current.Dispatcher;

        void Open(string page)
        {
            if (window is null)
            {
                window = new WebWindow(isPopup: false);
                window.Closed += (_, _) => Application.Current.Shutdown();
                window.Show();
            }

            window.ComeToFront();
            _ = window.GoToAsync(page);
        }

        Task.Run(() =>
        {
            try
            {
                using var pages = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
                while (pages.ReadLine() is { } page)
                    ui.BeginInvoke(() => Open(page));
            }
            catch (Exception ex)
            {
                ClientLog.Error("WebWindow.RunAsProgram", ex);
            }

            ui.BeginInvoke(() => Application.Current.Shutdown());
        });
    }

    private void ComeToFront()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        // Windows does not let a program take the front from another one, but a topmost window is above all others.
        Topmost = true;
        Activate();
        Topmost = false;
    }

    private async Task GoToAsync(string page)
    {
        if (!WebWindowRules.IsPage(page))
            return;

        try
        {
            (await StartAsync()).Navigate(page);
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            ClientLog.ErrorThrottled("WebWindow", ex);
            ShowMessage(Strings.Get("WebMissing"));
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("WebWindow", ex);
            ShowMessage(Strings.Get("WebPageFailed"));
        }
    }

    // ---- the browser inside ----

    private Task<CoreWebView2> StartAsync() => _starting ??= StartOnceAsync();

    private async Task<CoreWebView2> StartOnceAsync()
    {
        _environment ??= await CoreWebView2Environment.CreateAsync(null, DataFolder);
        var options = _environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true; // nothing is kept for the next player
        await _view.EnsureCoreWebView2Async(_environment, options);

        var browser = _view.CoreWebView2;
        var settings = browser.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false; // Ctrl+P, F12 and the like
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        await browser.AddScriptToExecuteOnDocumentCreatedAsync(NoFileDialogs);

        browser.NavigationStarting += (_, e) =>
        {
            if (WebWindowRules.MayGoTo(e.Uri))
                return;

            e.Cancel = true;
            Refuse(e.Uri);
        };
        browser.NewWindowRequested += OnNewWindow;
        browser.LaunchingExternalUriScheme += (_, e) =>
        {
            e.Cancel = true; // Windows would ask the player first, and start any program
            OpenProgram(e.Uri);
        };
        browser.DownloadStarting += (_, e) =>
        {
            e.Cancel = true;
            ShowNotice(Strings.Get("WebNoDownloads"));
        };
        browser.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny; // camera, place, notices...
        browser.WindowCloseRequested += (_, _) => Close();
        browser.HistoryChanged += (_, _) => BackButton.IsEnabled = browser.CanGoBack;
        browser.SourceChanged += (_, _) => ShowSite(browser.Source);
        browser.NavigationCompleted += (_, e) =>
        {
            // "Canceled" is a page that was refused, or a link to a program: the old page is still there.
            if (!e.IsSuccess && e.HttpStatusCode == 0
                && e.WebErrorStatus is not (CoreWebView2WebErrorStatus.OperationCanceled or CoreWebView2WebErrorStatus.ConnectionAborted))
                ShowNotice(Strings.Get("WebPageFailed"));
        };
        browser.ProcessFailed += (_, e) =>
        {
            ClientLog.Info("WebWindow", $"The browser engine failed: {e.ProcessFailedKind} {e.Reason}");
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                Close();
            else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                browser.Reload();
        };
        return browser;
    }

    /// <summary>
    /// "Sign in through Steam" opens a second window and tells the first one when it is done, so it has to be a real second window
    /// and not the same one with another page.
    /// </summary>
    private async void OnNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true; // never one that Edge makes itself
        if (WebWindowRules.IsProgramLink(e.Uri))
        {
            OpenProgram(e.Uri);
            return;
        }

        if (!WebWindowRules.MayGoTo(e.Uri))
        {
            Refuse(e.Uri);
            return;
        }

        if (Application.Current.Windows.OfType<WebWindow>().Count() >= MostWindows)
            return;

        var deferral = e.GetDeferral();
        var popup = new WebWindow(isPopup: true);
        try
        {
            popup.Show();
            e.NewWindow = await popup.StartAsync();
            popup.ComeToFront();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("WebWindow.OnNewWindow", ex);
            popup.Close();
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OpenProgram(string link)
    {
        if (!WebWindowRules.IsProgramLink(link))
        {
            Refuse(link);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(new Uri(link).AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ClientLog.ErrorThrottled("WebWindow.OpenProgram", ex); // that program is not installed
        }
    }

    private void Refuse(string address)
    {
        // When a login does not work, this line says which site is missing in WebWindowRules.
        ClientLog.Info("WebWindow", "Not opened: " + WebWindowRules.PlaceOf(address));
        ShowNotice(Strings.Get("WebOnlyFaceit"));
    }

    // ---- what the player sees ----

    private void ShowSite(string address)
    {
        var site = Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Host : "";
        SiteText.Text = site.StartsWith("www.", StringComparison.Ordinal) ? site[4..] : site;
        if (_isPopup && site.Length > 0)
            Title = SiteText.Text; // its button on the bar
    }

    private void ShowNotice(string text)
    {
        _noticeTimer.Stop();
        NoticeText.Text = text;
        if (text.Length > 0)
            _noticeTimer.Start();
    }

    /// <summary>Instead of the page. The browser is a window of its own that covers everything else here, so it has to go.</summary>
    private void ShowMessage(string text)
    {
        _view.Visibility = Visibility.Collapsed;
        MessageText.Text = text;
    }

    private void OnBack(object sender, RoutedEventArgs e) => _view.CoreWebView2?.GoBack();

    private void OnReload(object sender, RoutedEventArgs e) => _view.CoreWebView2?.Reload();

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isPopup)
            DragMove();
    }
}
