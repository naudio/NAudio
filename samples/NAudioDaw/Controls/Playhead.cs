using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using NAudioDaw.ViewModels;

namespace NAudioDaw.Controls;

/// <summary>The line that shows what is playing. It is over the tracks, so that they needn't be drawn again as it moves.</summary>
public sealed class Playhead : TimelineElement
{
    private static readonly Brush Fill = MakeBrush(0xFF, 0xE0, 0x8A);

    public Playhead()
    {
        IsHitTestVisible = false;
    }

    protected override void Connect(StudioViewModel studio)
    {
        base.Connect(studio);
        studio.PropertyChanged += OnStudioChanged;
    }

    protected override void Disconnect(StudioViewModel studio)
    {
        base.Disconnect(studio);
        studio.PropertyChanged -= OnStudioChanged;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Studio is not { } studio)
            return;
        var x = Math.Round(studio.View.ToX(studio.Position));
        if (x < -6 || x > ActualWidth + 6)
            return;
        dc.DrawRectangle(Fill, null, new Rect(x, 0, 1, ActualHeight));
        var top = new StreamGeometry();
        using (var context = top.Open())
        {
            context.BeginFigure(new Point(x - 5, 0), true, true);
            context.LineTo(new Point(x + 6, 0), true, false);
            context.LineTo(new Point(x + 0.5, 8), true, false);
        }
        dc.DrawGeometry(Fill, null, top);
    }

    private void OnStudioChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StudioViewModel.Position))
            InvalidateVisual();
    }
}
