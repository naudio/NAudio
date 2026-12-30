using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NAudioDaw.Engine;
using NAudioDaw.ViewModels;

namespace NAudioDaw.Controls;

/// <summary>The bar numbers above the tracks. Click to move the playhead, or drag to choose a range to loop.</summary>
public sealed class TimelineRuler : TimelineElement
{
    private const double LabelSpace = 46;
    private const double DragThreshold = 3;
    private const double EdgeReach = 5;

    private static readonly Brush Back = MakeBrush(0x24, 0x22, 0x26);
    private static readonly Brush Label = MakeBrush(0xC9, 0xC2, 0xB8);
    private static readonly Brush LoopOn = MakeBrush(0x8A, 0x6E, 0x2C);
    private static readonly Brush LoopOff = MakeBrush(0x40, 0x3D, 0x44);
    private static readonly Pen Line = MakePen(MakeBrush(0x6A, 0x65, 0x6E));

    /// <summary>Where a new range was dragged from, or the other end of the one being changed.</summary>
    private long anchor;
    private double downAt;
    private bool isSelecting;
    private LoopRange? before;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Studio is not { } studio)
            return;
        downAt = e.GetPosition(this).X;
        before = studio.LoopRange;
        anchor = FindEdge(downAt) switch
        {
            Edge.Start => before!.Value.End,
            Edge.End => before!.Value.Start,
            _ => FindFrame(studio, downAt),
        };
        isSelecting = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        Cursor = IsMouseCaptured || FindEdge(x) != null ? Cursors.SizeWE : Cursors.Arrow;
        if (!IsMouseCaptured || Studio is not { } studio || (!isSelecting && Math.Abs(x - downAt) < DragThreshold))
            return;
        isSelecting = true;
        if (x < 0 || x > ActualWidth)
            studio.View.Scroll += x < 0 ? -20 : 20;
        var frame = FindFrame(studio, x);
        studio.PreviewLoop(new LoopRange(Math.Min(anchor, frame), Math.Max(anchor, frame)));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured || Studio is not { } studio)
            return;
        var hasSelected = isSelecting;
        isSelecting = false;
        ReleaseMouseCapture();
        if (!hasSelected)
            studio.Seek(FindFrame(studio, downAt));
        // It could have been too short to change anything.
        else if (studio.LoopRange != before)
            studio.FinishLoop(studio.LoopRange);
    }

    /// <summary>Something else, such as another window, has taken the mouse.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (isSelecting)
            Studio?.FinishLoop(before);
        isSelecting = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(RenderSize));
        if (Studio is not { } studio)
            return;
        DrawLoop(dc, studio);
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

    private void DrawLoop(DrawingContext dc, StudioViewModel studio)
    {
        if (studio.LoopRange is not { } range)
            return;
        // No wider than it has to be, as WPF can't draw millions of pixels.
        var left = Math.Max(-10, studio.View.ToX(range.Start));
        var right = Math.Min(ActualWidth + 10, studio.View.ToX(range.End));
        if (right > left)
            dc.DrawRoundedRectangle(studio.IsLooping ? LoopOn : LoopOff, null, new Rect(left, 0, right - left, ActualHeight), 3, 3);
    }

    private Edge? FindEdge(double x)
    {
        if (Studio is not { LoopRange: { } range } studio)
            return null;
        if (Math.Abs(x - studio.View.ToX(range.End)) <= EdgeReach)
            return Edge.End;
        return Math.Abs(x - studio.View.ToX(range.Start)) <= EdgeReach ? Edge.Start : null;
    }

    private long FindFrame(StudioViewModel studio, double x) =>
        Math.Max(0, new TimeGrid(studio.Project).Snap(studio.View.ToFrame(Math.Clamp(x, 0, ActualWidth)), TimelineLanes.GetGrid(studio)));

    private enum Edge
    {
        Start,
        End,
    }
}
