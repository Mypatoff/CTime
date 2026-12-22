using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClubControl.Client.Windows;

/// <summary>
/// Small borderless notification at the top of the screen for the minute/cost warnings (SPEC
/// section 4) - closes itself after a few seconds. Replaces the old MessageBox, which looked like
/// an error dialog and needed someone to click OK to go away.
/// </summary>
public partial class ToastWindow : Window
{
    private static readonly TimeSpan VisibleDuration = TimeSpan.FromSeconds(3);
    private readonly DispatcherTimer _closeTimer;

    public ToastWindow(string message, bool isWarning)
    {
        InitializeComponent();
        MessageText.Text = message;
        Line.Fill = new SolidColorBrush(isWarning ? Color.FromRgb(0xFF, 0xA6, 0x2B) : Color.FromRgb(0x4F, 0x8D, 0xFF));

        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + 16;

        _closeTimer = new DispatcherTimer { Interval = VisibleDuration };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            Close();
        };
        _closeTimer.Start();
    }
}
