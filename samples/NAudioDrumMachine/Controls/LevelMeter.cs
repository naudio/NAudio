using System;
using System.Windows;
using System.Windows.Media;

namespace NAudioDrumMachine.Controls;

/// <summary>An upright level meter.</summary>
public class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush Track = MakeBrush(new SolidColorBrush(Color.FromRgb(0x0D, 0x0C, 0x0E)));
    private static readonly Brush Lit = MakeBrush(new LinearGradientBrush(
        new GradientStopCollection
        {
            new(Color.FromRgb(0xE0, 0x50, 0x3F), 0),
            new(Color.FromRgb(0xE5, 0xC0, 0x4B), 0.15),
            new(Color.FromRgb(0x3F, 0xAE, 0x6A), 0.4),
        },
        new Point(0, 0), new Point(0, 1)));

    /// <summary>From 0 to 1.</summary>
    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var all = new Rect(RenderSize);
        dc.DrawRoundedRectangle(Track, null, all, 2, 2);
        // Cut off the top rather than drawing less, so that the colour shows the level.
        var top = ActualHeight * (1 - Math.Clamp(Level, 0, 1));
        dc.PushClip(new RectangleGeometry(new Rect(0, top, ActualWidth, ActualHeight - top)));
        dc.DrawRoundedRectangle(Lit, null, all, 2, 2);
        dc.Pop();
    }

    private static Brush MakeBrush(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
