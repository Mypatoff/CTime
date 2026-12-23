using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ClubControl.Client.Native;
using ClubControl.Client.Resources;
using ClubControl.Shared;
using ClubControl.Shared.Dto;

namespace ClubControl.Client.Windows;

/// <summary>
/// One fullscreen, borderless, topmost instance per monitor (SPEC section 4). Re-asserts topmost
/// every 2 s because some windows (e.g. Task Manager) can otherwise steal the foreground.
/// </summary>
public partial class LockWindow : Window
{
    // The light of the room: blue = this PC is free, orange = its player should go to the admin.
    private static readonly Color FreeLight = Color.FromRgb(0x4F, 0x8D, 0xFF), FreeShade = Color.FromRgb(0x1F, 0x35, 0x68);
    private static readonly Color LimitLight = Color.FromRgb(0xFF, 0xA6, 0x2B), LimitShade = Color.FromRgb(0x5B, 0x3A, 0x12);

    private readonly DispatcherTimer _topmostTimer;
    private bool _mayClose;
    private string _shownShape = "";

    public LockWindow(System.Drawing.Rectangle bounds)
    {
        InitializeComponent();

        // Roughly the right place already; OnSourceInitialized sets the exact one in real pixels.
        Bounds = bounds;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;

        SizeChanged += (_, e) =>
        {
            var scale = PlayerScreen.Scale(e.NewSize.Width, e.NewSize.Height);
            Root.LayoutTransform = new ScaleTransform(scale, scale);
        };

        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _topmostTimer.Tick += (_, _) =>
        {
            ShowClock();
            WindowPlacement.Cover(this, Bounds); // Windows may have moved it when the resolution changed
            ReassertTopmost();
        };
        Loaded += (_, _) => _topmostTimer.Start();
        Closed += (_, _) => _topmostTimer.Stop();
        ShowClock();
    }

    /// <summary>The monitor it covers, in real pixels.</summary>
    public System.Drawing.Rectangle Bounds { get; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowPlacement.RemoveWindowMenu(this);
        WindowPlacement.Cover(this, Bounds);
    }

    /// <summary>The only way to close it. Whatever else asks for it (a key, another program) comes from the player.</summary>
    public void CloseForReal()
    {
        _mayClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !_mayClose;
        base.OnClosing(e);
    }

    /// <summary>True while the unlock prompt is open: re-asserting would put this window above it and steal its focus.</summary>
    public bool PauseTopmost { get; set; }

    private void ReassertTopmost()
    {
        if (PauseTopmost)
            return;

        Topmost = false;
        Topmost = true;
        Activate();
    }

    /// <param name="pcNumber">The last number the server told this PC; null when it has none yet.</param>
    public void Render(ClientSettingsDto settings, LockInfo? info, int? pcNumber)
    {
        var limitReached = info?.LimitReached == true;
        var light = limitReached ? LimitLight : FreeLight;

        // Without a number the club's name stands there instead.
        ClubNameText.Text = pcNumber is null ? "" : settings.ClubName;
        ShowShape(pcNumber?.ToString(CultureInfo.InvariantCulture) ?? settings.ClubName);
        NumberShape.Fill = LitFromBelow(light, limitReached ? LimitShade : FreeShade);

        MessageText.Text = limitReached ? Strings.Get("PleaseGoToAdmin") : pcNumber is null ? "" : Strings.Get("PcFree");
        MessageText.Foreground = new SolidColorBrush(limitReached ? LimitLight : Color.FromRgb(0xF4, 0xF2, 0xEE));
        PcInfoText.Text = info?.TariffName ?? "";
        CustomText.Text = settings.LockScreenText;
        foreach (var text in new[] { MessageText, PcInfoText, CustomText })
            text.Visibility = string.IsNullOrWhiteSpace(text.Text) ? Visibility.Collapsed : Visibility.Visible;

        Wall.Light(light, x: null, animate: false);
        Wall.Breathe(!limitReached);
        Strip.Light(light, animate: false);
    }

    private void ShowClock() => ClockText.Text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The outline of the letters, not text: only so it stands exactly on the strip, whatever the font leaves empty below.</summary>
    private void ShowShape(string text)
    {
        if (text == _shownShape)
            return;

        _shownShape = text;
        var font = new Typeface((FontFamily)FindResource("DisplayFont"), FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal);
        NumberShape.Data = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, 200, Brushes.White, 1)
            .BuildGeometry(new Point());
    }

    private static Brush LitFromBelow(Color light, Color shade) => new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromRgb(Whiter(light.R), Whiter(light.G), Whiter(light.B)), 0), new(light, 0.42), new(shade, 1)
    }, new Point(0, 1), new Point(0, 0));

    private static byte Whiter(byte value) => (byte)(value + (255 - value) * 0.82);

    private void OnFloorSizeChanged(object sender, SizeChangedEventArgs e) => Wall.FloorHeight = e.NewSize.Height;
}
