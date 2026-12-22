using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ClubControl.Client.Native;
using ClubControl.Shared;
using ClubControl.Shell.Native;
using ClubControl.Shell.Resources;

namespace ClubControl.Shell.Windows;

/// <summary>
/// The bar at the bottom: open windows, volume, mouse speed, keyboard language, clock. It never takes the keyboard away from a game,
/// and hides while a game covers the screen or the PC is locked.
/// </summary>
public partial class BarWindow : Window
{
    private sealed record WindowEntry(IntPtr Handle, string Title, bool IsInFront);

    private const double DesignHeight = 60;

    private readonly double _scale = PlayerScreen.Scale(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    private readonly Popup _volumePopup;
    private readonly Popup _mousePopup;
    private readonly Slider _volumeSlider = new() { Minimum = 0, Maximum = 100 };
    private readonly CheckBox _muteBox = new();
    private readonly Slider _mouseSlider = new() { Minimum = MouseSettings.MinSpeed, Maximum = MouseSettings.MaxSpeed, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly CheckBox _accelerationBox = new();
    private readonly TextBlock _volumeLabel = new();
    private readonly TextBlock _mouseLabel = new();

    private List<WindowEntry> _windows = new();
    private bool _isShowingValues; // the sliders are being set by the program, not by the player
    private int _secondsPopupUnused;

    public BarWindow()
    {
        InitializeComponent();

        // As large as on the game screen behind it (PlayerScreen).
        Root.LayoutTransform = new ScaleTransform(_scale, _scale);
        Height = Math.Round(DesignHeight * _scale);
        Width = SystemParameters.PrimaryScreenWidth;
        Left = 0;
        Top = SystemParameters.PrimaryScreenHeight - Height;

        _volumePopup = MakePopup(VolumeButton, _volumeLabel, _volumeSlider, _muteBox);
        _mousePopup = MakePopup(MouseButton1, _mouseLabel, _mouseSlider, _accelerationBox);

        _volumeSlider.ValueChanged += (_, _) => ByPlayer(() => Volume.Set((int)_volumeSlider.Value));
        _muteBox.Click += (_, _) => ByPlayer(() => Volume.SetMuted(_muteBox.IsChecked == true));
        _mouseSlider.ValueChanged += (_, _) => ByPlayer(SetMouse);
        _accelerationBox.Click += (_, _) => ByPlayer(SetMouse);

        Refresh();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowStyles.MakeBar(this);

        var scale = VisualTreeHelper.GetDpi(this);
        ScreenLayout.ReserveBottom((int)Math.Round(Width * scale.DpiScaleX),
            (int)Math.Round(SystemParameters.PrimaryScreenHeight * scale.DpiScaleY), (int)Math.Round(Height * scale.DpiScaleY));
    }

    public void ApplyLanguage()
    {
        _volumeLabel.Text = Strings.Get("Volume");
        _muteBox.Content = Strings.Get("Mute");
        _mouseLabel.Text = Strings.Get("MouseSpeed");
        _accelerationBox.Content = Strings.Get("MouseAcceleration");
        MouseButton1.ToolTip = Strings.Get("MouseSpeed");
        VolumeButton.ToolTip = Strings.Get("Volume");
        LanguageButton.ToolTip = Strings.Get("KeyboardLanguage");
    }

    /// <summary>Called every second. False while something covers the whole screen (a game, the lock screen).</summary>
    public bool Refresh()
    {
        ClockText.Text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        ClockText.ToolTip = DateTime.Now.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        // The lock screen is looked for separately: with its password window in front it is not the front window itself.
        var isCovered = TopWindows.IsLockScreenUp() || TopWindows.IsFullScreenProgramInFront();
        if (isCovered)
            _volumePopup.IsOpen = _mousePopup.IsOpen = false;
        var visibility = isCovered ? Visibility.Hidden : Visibility.Visible;
        if (PresentationSource.FromVisual(this) is not null && Visibility != visibility) // not before the window is shown
            Visibility = visibility;
        if (isCovered)
            return false;

        RefreshWindows();
        LanguageButton.Content = OpenWindows.KeyboardLanguage();
        ShowVolume();
        CloseForgottenPopups();
        return true;
    }

    private void RefreshWindows()
    {
        var inFront = OpenWindows.InFront;
        var open = OpenWindows.List().ToDictionary(window => window.Handle);

        // Buttons keep their place: known windows first in their old order, new ones at the end.
        var order = _windows.Select(button => button.Handle).Where(open.ContainsKey);
        var windows = order.Concat(open.Keys).Distinct()
            .Select(handle => new WindowEntry(handle, open[handle].Title, handle == inFront))
            .ToList();

        if (windows.SequenceEqual(_windows))
            return;

        _windows = windows;
        WindowList.ItemsSource = windows;
    }

    private void ShowVolume()
    {
        var volume = Volume.Get();
        VolumeButton.Visibility = volume is null ? Visibility.Collapsed : Visibility.Visible;
        if (volume is not { } now)
            return;

        var isSilent = now.Muted || now.Percent == 0;
        VolumeText.Text = now.Percent.ToString(CultureInfo.InvariantCulture);
        SoundWave.Visibility = isSilent ? Visibility.Hidden : Visibility.Visible;
        SoundOff.Visibility = isSilent ? Visibility.Visible : Visibility.Hidden;
        ByProgram(() =>
        {
            if (!_volumeSlider.IsMouseCaptureWithin)
                _volumeSlider.Value = now.Percent;
            _muteBox.IsChecked = now.Muted;
        });
    }

    private void OnWindow(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is WindowEntry button)
        {
            OpenWindows.Switch(button.Handle);
            RefreshWindows();
        }
    }

    private void OnLanguage(object sender, RoutedEventArgs e) => OpenWindows.NextKeyboardLanguage();

    private void OnVolume(object sender, RoutedEventArgs e)
    {
        ShowVolume();
        Toggle(_volumePopup);
    }

    private void OnMouse(object sender, RoutedEventArgs e)
    {
        var (speed, acceleration) = MouseSettings.Get();
        ByProgram(() =>
        {
            _mouseSlider.Value = speed;
            _accelerationBox.IsChecked = acceleration;
        });
        Toggle(_mousePopup);
    }

    private void SetMouse() => MouseSettings.Set((int)_mouseSlider.Value, _accelerationBox.IsChecked == true);

    // ---- the small panels above the volume and mouse buttons ----

    private Popup MakePopup(UIElement button, TextBlock label, Slider slider, CheckBox box)
    {
        label.Foreground = Brushes.White;
        label.FontSize = 18;
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(0, 0, 0, 12);
        slider.Style = (Style)FindResource("SliderStyle");
        box.Style = (Style)FindResource("CheckStyle");
        box.Margin = new Thickness(0, 16, 0, 0);

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        panel.Children.Add(label);
        panel.Children.Add(slider);
        panel.Children.Add(box);

        return new Popup
        {
            PlacementTarget = button,
            Placement = PlacementMode.Top,
            AllowsTransparency = true,
            StaysOpen = true, // the bar is never the active window, so Windows would not tell it about a click elsewhere
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x24, 0x25, 0x2D)),
                CornerRadius = new CornerRadius(6),
                Child = panel,
                LayoutTransform = new ScaleTransform(_scale, _scale)
            }
        };
    }

    private void Toggle(Popup popup)
    {
        var open = !popup.IsOpen;
        _volumePopup.IsOpen = _mousePopup.IsOpen = false;
        popup.IsOpen = open;
        _secondsPopupUnused = 0;
    }

    /// <summary>Closes a panel a few seconds after the mouse has left it.</summary>
    private void CloseForgottenPopups()
    {
        var isUsed = IsMouseOver || _volumePopup.Child.IsMouseOver || _mousePopup.Child.IsMouseOver;
        _secondsPopupUnused = isUsed ? 0 : _secondsPopupUnused + 1;
        if (_secondsPopupUnused >= 3)
            _volumePopup.IsOpen = _mousePopup.IsOpen = false;
    }

    private void ByPlayer(Action action)
    {
        if (!_isShowingValues)
            action();
    }

    private void ByProgram(Action action)
    {
        _isShowingValues = true;
        try
        {
            action();
        }
        finally
        {
            _isShowingValues = false;
        }
    }
}
