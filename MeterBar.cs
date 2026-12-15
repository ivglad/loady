using System.Windows;
using System.Windows.Media;

namespace Loady;

/// <summary>Small rounded load bar drawn directly (avoids ProgressBar template quirks).</summary>
public sealed class MeterBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(MeterBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? Track
    {
        get => (Brush?)GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double r = Math.Min(h / 2, 3.0);
        var track = Track ?? Brushes.DimGray;
        dc.DrawRoundedRectangle(track, null, new Rect(0, 0, w, h), r, r);
        double v = Math.Clamp(Value, 0, 100);
        if (v <= 0) return;
        double fw = w * v / 100.0;
        if (fw < 0.5) return;
        var fill = Fill ?? Brushes.DeepSkyBlue;
        dc.DrawRoundedRectangle(fill, null, new Rect(0, 0, fw, h), Math.Min(r, fw / 2), Math.Min(r, fw / 2));
    }
}
