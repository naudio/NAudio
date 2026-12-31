using System;
using System.Windows;
using System.Windows.Media;
using NAudioMediaPlayer.Engine;

namespace NAudioMediaPlayer.Controls;

/// <summary>Draws the equalizer's curve.</summary>
public sealed class CurveView : FrameworkElement
{
    public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(nameof(Curve), typeof(double[]), typeof(CurveView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(nameof(Line), typeof(Brush), typeof(CurveView),
        new FrameworkPropertyMetadata(Brushes.Lime, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridProperty = DependencyProperty.Register(nameof(Grid), typeof(Brush), typeof(CurveView),
        new FrameworkPropertyMetadata(Brushes.DarkGreen, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Range = 15;

    /// <summary>In decibels, at frequencies that are evenly spaced by pitch.</summary>
    public double[]? Curve
    {
        get => (double[]?)GetValue(CurveProperty);
        set => SetValue(CurveProperty, value);
    }

    public Brush Line
    {
        get => (Brush)GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public Brush Grid
    {
        get => (Brush)GetValue(GridProperty);
        set => SetValue(GridProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        for (var hz = 31.25; hz < EqualizerCurve.HighestHz; hz *= 2)
        {
            var x = ActualWidth * Math.Log(hz / EqualizerCurve.LowestHz) / Math.Log(EqualizerCurve.HighestHz / EqualizerCurve.LowestHz);
            dc.DrawRectangle(Grid, null, new Rect(Math.Round(x), 0, 1, ActualHeight));
        }
        dc.DrawRectangle(Grid, null, new Rect(0, Math.Round(ActualHeight / 2), ActualWidth, 1));
        if (Curve is not { Length: > 1 } curve)
            return;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(GetPoint(0), false, false);
            for (var i = 1; i < curve.Length; i++)
                context.LineTo(GetPoint(i), true, true);
        }
        geometry.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        dc.DrawGeometry(null, new Pen(Line, 1.5), geometry);
        dc.Pop();

        Point GetPoint(int i) => new(ActualWidth * i / (curve.Length - 1), ActualHeight / 2 * (1 - curve[i] / Range));
    }
}
