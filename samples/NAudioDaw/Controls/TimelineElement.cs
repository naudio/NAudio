using System.Globalization;
using System.Windows;
using System.Windows.Media;
using NAudioDaw.ViewModels;

namespace NAudioDaw.Controls;

/// <summary>Something drawn along the timeline.</summary>
public abstract class TimelineElement : FrameworkElement
{
    private static readonly Typeface Font = new("Segoe UI");

    protected TimelineElement()
    {
        ClipToBounds = true;
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is StudioViewModel old)
                Disconnect(old);
            if (e.NewValue is StudioViewModel studio)
                Connect(studio);
            InvalidateVisual();
        };
    }

    protected StudioViewModel? Studio => DataContext as StudioViewModel;

    protected virtual void Connect(StudioViewModel studio)
    {
        studio.View.Changed += InvalidateVisual;
        studio.ClipsChanged += InvalidateVisual;
    }

    protected virtual void Disconnect(StudioViewModel studio)
    {
        studio.View.Changed -= InvalidateVisual;
        studio.ClipsChanged -= InvalidateVisual;
    }

    protected FormattedText MakeText(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected static Brush MakeBrush(byte red, byte green, byte blue, byte alpha = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }

    protected static Pen MakePen(Brush brush, double thickness = 1)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}
