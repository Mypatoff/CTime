using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClubControl.Client.Look;

/// <summary>The shape of the main buttons: the top left and bottom right corners are cut off, like the letters of the club's font.</summary>
public sealed class CutCornerBorder : Decorator
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(CutCornerBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double Cut { get; set; } = 20;

    protected override void OnRender(DrawingContext drawing)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < Cut || height < Cut)
            return;

        var shape = new StreamGeometry();
        using (var pen = shape.Open())
        {
            pen.BeginFigure(new Point(Cut, 0), isFilled: true, isClosed: true);
            pen.LineTo(new Point(width, 0), false, false);
            pen.LineTo(new Point(width, height - Cut), false, false);
            pen.LineTo(new Point(width - Cut, height), false, false);
            pen.LineTo(new Point(0, height), false, false);
            pen.LineTo(new Point(0, Cut), false, false);
        }
        shape.Freeze();
        drawing.DrawGeometry(Fill, null, shape);
    }
}
