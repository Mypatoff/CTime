using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClubControl.Client.Look;

/// <summary>
/// The background of everything players see: a dark slatted wall, lit from behind the desk by the light strip (<see cref="LightStrip"/>).
/// All colour comes from that light. It is drawn once; only its brushes change, so it costs nothing while nothing moves.
/// </summary>
public sealed class LitWall : FrameworkElement
{
    private static readonly Brush Wall = Frozen(new SolidColorBrush(Color.FromRgb(0x1C, 0x1D, 0x23)));
    private static readonly Brush Floor = Frozen(new SolidColorBrush(Color.FromRgb(0x11, 0x12, 0x17)));
    private static readonly Brush Slats = Frozen(MakeSlats());
    private static readonly Brush Shade = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0xDB, 0x10, 0x11, 0x16), 0),
        new(Color.FromArgb(0x5C, 0x10, 0x11, 0x16), 0.44),
        new(Color.FromArgb(0x00, 0x10, 0x11, 0x16), 0.78)
    }, new Point(0, 0), new Point(0, 1)));

    // How strong the light still is on its way from the strip to the edge of its reach.
    private static readonly (double Offset, double Strength)[] Falloff = { (0, 1), (0.32, 0.55), (0.66, 0.16), (1, 0) };

    private readonly RadialGradientBrush _light = new() { MappingMode = BrushMappingMode.Absolute, RadiusX = 1200, RadiusY = 850 };
    private readonly LinearGradientBrush _floorLight = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };

    private double _floorHeight = 174;
    private double? _lightX;

    public LitWall()
    {
        IsHitTestVisible = false;
        foreach (var (offset, _) in Falloff)
            _light.GradientStops.Add(new GradientStop(Colors.Transparent, offset));
        _floorLight.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        _floorLight.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
    }

    /// <summary>How much of the wall the light fills, 0 to 1.</summary>
    public double Strength { get; set; } = 0.62;

    /// <summary>From the bottom up to the light strip.</summary>
    public double FloorHeight
    {
        get => _floorHeight;
        set
        {
            _floorHeight = value;
            PlaceLight(animate: false);
            InvalidateVisual();
        }
    }

    /// <param name="x">Where the light is brightest; null = the middle.</param>
    public void Light(Color color, double? x, bool animate)
    {
        for (var i = 0; i < Falloff.Length; i++)
            Motion.Fade(_light.GradientStops[i], GradientStop.ColorProperty, WithAlpha(color, Falloff[i].Strength * Strength), animate);
        Motion.Fade(_floorLight.GradientStops[0], GradientStop.ColorProperty, WithAlpha(color, 0.26), animate);
        Motion.Fade(_floorLight.GradientStops[1], GradientStop.ColorProperty, WithAlpha(color, 0), animate);

        _lightX = x;
        PlaceLight(animate);
    }

    /// <summary>The light slowly gets weaker and stronger: a free PC looks awake from across the room.</summary>
    public void Breathe(bool on)
    {
        if (!on || !Motion.IsCheap)
        {
            _light.BeginAnimation(Brush.OpacityProperty, null);
            return;
        }

        var breath = new DoubleAnimation(1, 0.68, TimeSpan.FromSeconds(3))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Timeline.SetDesiredFrameRate(breath, 15); // it is slow, and this runs for hours
        _light.BeginAnimation(Brush.OpacityProperty, breath);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var all = new Rect(RenderSize);
        drawing.DrawRectangle(Wall, null, all);
        drawing.DrawRectangle(_light, null, all);
        drawing.DrawRectangle(Slats, null, all);
        drawing.DrawRectangle(Shade, null, all);

        var floorHeight = Math.Min(FloorHeight, ActualHeight);
        var top = ActualHeight - floorHeight;
        drawing.DrawRectangle(Floor, null, new Rect(0, top, ActualWidth, floorHeight));
        drawing.DrawRectangle(_floorLight, null, new Rect(0, top, ActualWidth, Math.Min(130, floorHeight)));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        PlaceLight(animate: false);
    }

    private void PlaceLight(bool animate)
    {
        var center = new Point(_lightX ?? ActualWidth / 2, ActualHeight - FloorHeight - 16);
        Motion.Move(_light, RadialGradientBrush.CenterProperty, center, animate);
        Motion.Move(_light, RadialGradientBrush.GradientOriginProperty, center, animate);
    }

    /// <summary>64 wide and repeated: a hairline of light on the edge of a slat, the slat, the dark gap to the next one.</summary>
    private static Brush MakeSlats()
    {
        var edge = Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF);
        var gap = Color.FromArgb(0xC7, 0x0A, 0x0A, 0x0E);
        return new LinearGradientBrush(new GradientStopCollection
        {
            new(edge, 0), new(edge, 2 / 64.0),
            new(Colors.Transparent, 2 / 64.0), new(Color.FromArgb(0, 0x0A, 0x0A, 0x0E), 52 / 64.0),
            new(gap, 52 / 64.0), new(gap, 1)
        })
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(64, 0),
            SpreadMethod = GradientSpreadMethod.Repeat
        };
    }

    private static Color WithAlpha(Color color, double alpha) => Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B);

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
