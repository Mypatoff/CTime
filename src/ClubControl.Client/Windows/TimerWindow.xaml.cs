using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClubControl.Client.Native;
using ClubControl.Client.Resources;
using ClubControl.Shared;

namespace ClubControl.Client.Windows;

/// <summary>
/// Small faint always-on-top corner label (SPEC section 4). Shows the running session and/or the manual-unlock badge.
/// It is click-through and never takes focus, so mouse clicks and keys go to the game underneath, and it
/// hides itself while a full-screen program (a game) is in front. While the player looks at the game screen (SPEC 7d) it is a
/// large part of it, in the top right corner.
/// </summary>
public partial class TimerWindow : Window
{
    public TimerWindow()
    {
        InitializeComponent();

        // The size follows the text, so keep the right edge fixed whenever it changes.
        SizeChanged += (_, _) => PlaceInCorner();

        var watcher = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        watcher.Tick += (_, _) => FollowScreen();
        Closed += (_, _) => watcher.Stop();
        watcher.Start();
        FollowScreen();
    }

    private const double FaintOpacity = 0.55;
    private bool _isLarge;

    private void FollowScreen()
    {
        var isLarge = GameScreenSignal.IsRunning() && TopWindows.IsGameScreenInFront();
        if (isLarge != _isLarge)
            SetLarge(isLarge);

        Opacity = TopWindows.IsFullScreenProgramInFront() ? 0 : isLarge ? 1 : FaintOpacity;
    }

    /// <summary>Large: the sizes and the place that belong to the top line of the game screen (DesktopWindow.xaml).</summary>
    private void SetLarge(bool isLarge)
    {
        _isLarge = isLarge;
        Plate.Background = isLarge ? null : new SolidColorBrush(Color.FromArgb(0xB3, 0x11, 0x12, 0x17));
        Plate.Padding = isLarge ? new Thickness(0) : new Thickness(9, 2, 9, 2);
        Plate.LayoutTransform = isLarge ? new ScaleTransform(ScreenScale, ScreenScale) : Transform.Identity;
        MainText.FontSize = isLarge ? 38 : 15;
        SubText.FontSize = isLarge ? 26 : 11;
        BadgeText.FontSize = isLarge ? 20 : 11;
        PlaceInCorner();
    }

    private static double ScreenScale => PlayerScreen.Scale(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

    private void PlaceInCorner()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - ActualWidth - (_isLarge ? 96 * ScreenScale : 12);
        Top = workArea.Top + (_isLarge ? 56 * ScreenScale : 8);
    }

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;  // mouse clicks pass through to the window below
    private const int WsExToolWindow = 0x80;   // not in Alt+Tab
    private const int WsExNoActivate = 0x08000000; // never takes focus from the game

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    public void ShowSession(SessionType type, int remainingSeconds, int elapsedSeconds, int currentCostUzs)
    {
        if (type == SessionType.Prepay)
        {
            MainText.Text = FormatTime(remainingSeconds);
            SubText.Text = Strings.Get("Remaining");
            Gap.Text = "  ";
        }
        else
        {
            MainText.Text = FormatTime(elapsedSeconds);
            SubText.Text = Gap.Text = ""; // the client never sees the price of a session
        }
    }

    public void ClearSession()
    {
        MainText.Text = SubText.Text = Gap.Text = "";
    }

    /// <summary>The small "Repair" line (staff opened the PC with the unlock hotkey). Null hides it.</summary>
    public void SetBadge(string? text)
    {
        BadgeText.Text = text ?? "";
        BadgeText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string FormatTime(int totalSeconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{span.Minutes:D2}:{span.Seconds:D2}";
    }
}
