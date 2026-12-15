using System.Windows;
using System.Windows.Media;

namespace Loady;

/// <summary>Compact 0..100 history line with a soft area fill. Null samples break the line.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IEnumerable<double?>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<double?>? Values
    {
        get => (IEnumerable<double?>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 2 || h <= 2 || Values == null) return;
        var values = Values.ToList();
        if (values.Count == 0) return;

        var stroke = Stroke ?? Brushes.White;
        double thickness = Math.Max(1, StrokeThickness);
        double top = thickness / 2 + 1;
        double bottom = h - thickness / 2 - 1;
        double plotH = bottom - top;
        if (plotH <= 0) return;

        double step = values.Count > 1 ? w / (values.Count - 1) : 0;
        var pen = new Pen(stroke, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();

        Brush? area = null;
        if (stroke is SolidColorBrush scb)
        {
            var soft = new SolidColorBrush(Color.FromArgb(28, scb.Color.R, scb.Color.G, scb.Color.B));
            soft.Freeze();
            area = soft;
        }

        int index = 0;
        while (index < values.Count)
        {
            while (index < values.Count && !values[index].HasValue) index++;
            if (index >= values.Count) break;
            int start = index;
            while (index < values.Count && values[index].HasValue) index++;
            int end = index; // exclusive

            if (end - start == 1)
            {
                double x = start * step;
                double y = Y(values[start]!.Value, top, plotH);
                dc.DrawEllipse(stroke, null, new Point(x, y), thickness * 0.8, thickness * 0.8);
                continue;
            }

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(new Point(start * step, Y(values[start]!.Value, top, plotH)), false, false);
                for (int i = start + 1; i < end; i++)
                    ctx.LineTo(new Point(i * step, Y(values[i]!.Value, top, plotH)), true, true);
            }
            line.Freeze();

            if (area != null)
            {
                var fill = new StreamGeometry();
                using (var ctx = fill.Open())
                {
                    ctx.BeginFigure(new Point(start * step, bottom), true, true);
                    for (int i = start; i < end; i++)
                        ctx.LineTo(new Point(i * step, Y(values[i]!.Value, top, plotH)), true, false);
                    ctx.LineTo(new Point((end - 1) * step, bottom), true, false);
                }
                fill.Freeze();
                dc.DrawGeometry(area, null, fill);
            }
            dc.DrawGeometry(null, pen, line);
        }
    }

    private static double Y(double value, double top, double plotH)
    {
        double v = Math.Clamp(value, 0, 100);
        return top + (1 - v / 100.0) * plotH;
    }
}
