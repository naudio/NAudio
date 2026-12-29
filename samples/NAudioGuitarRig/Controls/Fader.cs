using System;
using System.Windows;
using System.Windows.Media;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.Controls;

/// <summary>A vertical slider that works like a <see cref="Knob"/>. The middle of its travel is marked.</summary>
public class Fader : Knob
{
    private const double CapHeight = 13;

    protected override double DragPixels => Math.Max(1, ActualHeight - CapHeight);

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= CapHeight)
            return;
        // Makes the whole area respond to the mouse.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        var centre = ActualWidth / 2;
        var top = CapHeight / 2;
        var travel = ActualHeight - CapHeight;
        var mark = new Pen(MarkBrush, 0.8);
        for (var i = 0; i <= 6; i++)
        {
            var reach = i % 3 == 0 ? 9 : 6;
            var y = top + travel * i / 6;
            dc.DrawLine(mark, new Point(centre - reach, y), new Point(centre + reach, y));
        }
        dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(centre - 2, top - 2, 4, travel + 4), 2, 2);

        var cap = new Rect(centre - 7.5, travel * (1 - Position), 15, CapHeight);
        dc.DrawRoundedRectangle(CapBrush, new Pen(IsKeyboardFocused ? Brushes.Goldenrod : Brushes.Black, IsKeyboardFocused ? 1.8 : 0.8), cap, 2.5, 2.5);
        dc.DrawLine(new Pen(Brushes.WhiteSmoke, 1.6), new Point(cap.Left + 2, cap.Top + CapHeight / 2), new Point(cap.Right - 2, cap.Top + CapHeight / 2));
    }
}
