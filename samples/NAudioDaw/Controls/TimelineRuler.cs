using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NAudioDaw.Engine;

namespace NAudioDaw.Controls;

/// <summary>The bar numbers above the tracks. Click or drag to move the playhead.</summary>
public sealed class TimelineRuler : TimelineElement
{
    private const double LabelSpace = 46;

    private static readonly Brush Back = MakeBrush(0x24, 0x22, 0x26);
    private static readonly Brush Label = MakeBrush(0xC9, 0xC2, 0xB8);
    private static readonly Pen Line = MakePen(MakeBrush(0x6A, 0x65, 0x6E));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        CaptureMouse();
        SeekTo(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured)
            SeekTo(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(RenderSize));
        if (Studio is not { } studio)
            return;
        var framesPerBar = new TimeGrid(studio.Project).FramesPerBar;
        var step = 1L;
        while (step * framesPerBar / studio.View.FramesPerPixel < LabelSpace)
            step *= 2;
        for (var bar = (long)(studio.View.ToFrame(0) / framesPerBar) / step * step; ; bar += step)
        {
            var x = Math.Round(studio.View.ToX(bar * framesPerBar)) + 0.5;
            if (x > ActualWidth)
                break;
            dc.DrawLine(Line, new Point(x, ActualHeight * 0.35), new Point(x, ActualHeight));
            dc.DrawText(MakeText($"{bar + 1}", 11, Label), new Point(x + 4, ActualHeight * 0.28));
        }
    }

    private void SeekTo(Point point)
    {
        if (Studio is { } studio)
            studio.Seek(new TimeGrid(studio.Project).Snap(studio.View.ToFrame(Math.Clamp(point.X, 0, ActualWidth)), TimelineLanes.GetGrid(studio)));
    }
}
