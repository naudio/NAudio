using System;
using System.Windows;
using System.Windows.Media;
using NAudioDrumMachine.Engine;
using NAudioDrumMachine.ViewModels;

namespace NAudioDrumMachine.Controls;

/// <summary>Draws a sound dimly, and over it in colour the part that the pad's envelope lets through.</summary>
public class WaveformView : FrameworkElement
{
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(
        nameof(Shape), typeof(SoundShape), typeof(WaveformView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(WaveformView),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private DrumSound? measured;
    private float[] peaks = [];

    public SoundShape? Shape
    {
        get => (SoundShape?)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var columns = (int)ActualWidth;
        if (Shape is not { } shape || columns < 2)
            return;
        if (measured != shape.Sound || peaks.Length != columns)
        {
            peaks = Measure(shape.Sound, columns);
            measured = shape.Sound;
        }

        dc.PushOpacity(0.25);
        dc.DrawGeometry(Fill, null, Outline(_ => 1));
        dc.Pop();
        // A higher pitch gets through the sound sooner, so more of it fits inside the envelope.
        var secondsPerColumn = shape.Sound.Seconds / columns / Math.Pow(2, shape.PitchSemitones / 12);
        dc.DrawGeometry(Fill, null, Outline(column =>
        {
            var time = column * secondsPerColumn;
            if (time < shape.AttackSeconds)
                return time / shape.AttackSeconds;
            return shape.DecaySeconds >= DrumPad.FullDecay ? 1 : Math.Pow(10, -3 * (time - shape.AttackSeconds) / shape.DecaySeconds);
        }));
    }

    private StreamGeometry Outline(Func<int, double> gain)
    {
        var middle = ActualHeight / 2;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(0, middle), true, true);
            for (var i = 0; i < peaks.Length; i++)
                context.LineTo(new Point(i, middle - Height(i)), true, false);
            for (var i = peaks.Length - 1; i >= 0; i--)
                context.LineTo(new Point(i, middle + Height(i)), true, false);
        }
        geometry.Freeze();
        return geometry;

        double Height(int i) => Math.Max(0.5, peaks[i] * gain(i) * middle);
    }

    private static float[] Measure(DrumSound sound, int columns)
    {
        var result = new float[columns];
        for (var i = 0; i < columns; i++)
        {
            var start = (int)((long)i * sound.Frames / columns);
            var end = Math.Max(start + 1, (int)((long)(i + 1) * sound.Frames / columns));
            for (var frame = start; frame < end; frame++)
            {
                result[i] = Math.Max(result[i], Math.Abs(sound.Left.Data[frame]));
                if (sound.Right != null)
                    result[i] = Math.Max(result[i], Math.Abs(sound.Right.Data[frame]));
            }
            result[i] = Math.Min(result[i], 1);
        }
        return result;
    }
}
