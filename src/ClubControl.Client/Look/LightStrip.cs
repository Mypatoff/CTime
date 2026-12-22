using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClubControl.Client.Look;

/// <summary>The light strip itself: a thin bright line with a glow. It takes no height; it is drawn around its top edge.</summary>
public sealed class LightStrip : FrameworkElement
{
    private const double RunnerWidth = 420;

    private readonly SolidColorBrush _core = new();
    private readonly LinearGradientBrush _glow = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
    private readonly LinearGradientBrush _runner = new(new GradientStopCollection
    {
        new(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0), new(Colors.White, 0.5), new(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1)
    }, new Point(0, 0), new Point(1, 0)) { Opacity = 0 };
    private readonly TranslateTransform _runnerPlace = new(-RunnerWidth, 0);

    private static readonly Brush Hot = MakeHot();
    private bool _isRunning;

    public LightStrip()
    {
        IsHitTestVisible = false;
        foreach (var offset in new[] { 0, 0.3, 0.5, 0.7, 1 })
            _glow.GradientStops.Add(new GradientStop(Colors.Transparent, offset));
    }

    public void Light(Color color, bool animate)
    {
        Motion.Fade(_core, SolidColorBrush.ColorProperty, color, animate);

        var strengths = new byte[] { 0, 0x3A, 0xC8, 0x3A, 0 };
        for (var i = 0; i < strengths.Length; i++)
            Motion.Fade(_glow.GradientStops[i], GradientStop.ColorProperty, Color.FromArgb(strengths[i], color.R, color.G, color.B), animate);
    }

    /// <summary>A light runs along the strip while a game is starting, so nobody thinks the PC is frozen.</summary>
    public void Run(bool on)
    {
        if (_isRunning == on)
            return;

        _isRunning = on;
        _runner.Opacity = on ? 1 : 0;
        _runnerPlace.BeginAnimation(TranslateTransform.XProperty, !on ? null
            : new DoubleAnimation(-RunnerWidth, ActualWidth, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(_glow, null, new Rect(0, -30, ActualWidth, 60));
        drawing.DrawRectangle(_core, null, new Rect(0, -2, ActualWidth, 5));
        drawing.DrawRectangle(Hot, null, new Rect(0, -1, ActualWidth, 3));

        drawing.PushTransform(_runnerPlace);
        drawing.DrawRectangle(_runner, null, new Rect(0, -4, RunnerWidth, 9));
        drawing.Pop();
    }

    private static Brush MakeHot()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x9E, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }
}
