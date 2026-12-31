using System.Windows;
using System.Windows.Media;

namespace NAudioMediaPlayer.Controls;

/// <summary>Shows a time in seven-segment digits. The unlit segments can just be seen.</summary>
public sealed class LedClock : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(LedClock),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LitProperty = DependencyProperty.Register(nameof(Lit), typeof(Brush), typeof(LedClock),
        new FrameworkPropertyMetadata(Brushes.Lime, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnlitProperty = DependencyProperty.Register(nameof(Unlit), typeof(Brush), typeof(LedClock),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Thickness = 3;
    private const double Gap = 0.6;

    /// <summary>The lit segments of each digit. From the lowest bit: top, top right, bottom right, bottom, bottom left, top left, middle.</summary>
    private static readonly int[] Digits = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Lit
    {
        get => (Brush)GetValue(LitProperty);
        set => SetValue(LitProperty, value);
    }

    public Brush Unlit
    {
        get => (Brush)GetValue(UnlitProperty);
        set => SetValue(UnlitProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var height = ActualHeight;
        var width = height * 0.52;
        // From the right, so that the digits stay where they are when there are more of them.
        var x = ActualWidth;
        for (var i = Text.Length - 1; i >= 0; i--)
        {
            var c = Text[i];
            if (c == ':')
            {
                x -= Thickness * 2.4;
                dc.DrawRectangle(Lit, null, new Rect(x, height * 0.3 - Thickness / 2, Thickness, Thickness));
                dc.DrawRectangle(Lit, null, new Rect(x, height * 0.7 - Thickness / 2, Thickness, Thickness));
                x -= Thickness * 1.4;
                continue;
            }
            x -= width;
            var lit = char.IsAsciiDigit(c) ? Digits[c - '0'] : c == '-' ? 0x40 : 0;
            for (var segment = 0; segment < 7; segment++)
                dc.DrawGeometry((lit >> segment & 1) != 0 ? Lit : Unlit, null, MakeSegment(segment, x, width, height));
            x -= Thickness;
        }
    }

    private static StreamGeometry MakeSegment(int segment, double x, double width, double height)
    {
        const double half = Thickness / 2;
        var (left, right) = (x + half, x + width - half);
        var (top, middle, bottom) = (half, height / 2, height - half);
        var (from, to) = segment switch
        {
            0 => (new Point(left, top), new Point(right, top)),
            1 => (new Point(right, top), new Point(right, middle)),
            2 => (new Point(right, middle), new Point(right, bottom)),
            3 => (new Point(left, bottom), new Point(right, bottom)),
            4 => (new Point(left, middle), new Point(left, bottom)),
            5 => (new Point(left, top), new Point(left, middle)),
            _ => (new Point(left, middle), new Point(right, middle)),
        };
        var along = to - from;
        along.Normalize();
        var across = new Vector(along.Y, -along.X) * half;
        var (start, end) = (from + along * Gap, to - along * Gap);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, true, true);
            context.PolyLineTo([start + along * half + across, end - along * half + across, end, end - along * half - across, start + along * half - across], false, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
