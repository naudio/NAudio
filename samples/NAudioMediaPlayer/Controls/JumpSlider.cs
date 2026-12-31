using System;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace NAudioMediaPlayer.Controls;

/// <summary>A horizontal slider that jumps to wherever it is clicked, and can then be dragged from there.</summary>
public sealed class JumpSlider : Slider
{
    private const double SnapFraction = 0.05;

    private bool isScrubbing;
    private double grabbedAt;

    public JumpSlider() => Focusable = false;

    /// <summary>The mouse has gone down on it.</summary>
    public event EventHandler? ScrubStarted;

    /// <summary>The mouse has let go.</summary>
    public event EventHandler? ScrubFinished;

    /// <summary>A value that is easy to go back to, such as the middle.</summary>
    public double SnapTo { get; set; } = double.NaN;

    private Track? Bar => GetTemplateChild("PART_Track") as Track;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Bar is not { Thumb: { } thumb } bar || !CaptureMouse())
            return;
        e.Handled = true;
        var x = e.GetPosition(bar).X;
        // If the thumb is grabbed off its centre, keep it there rather than moving it.
        var offset = x - GetCentre(bar, thumb);
        grabbedAt = Math.Abs(offset) <= thumb.ActualWidth / 2 ? offset : 0;
        isScrubbing = true;
        ScrubStarted?.Invoke(this, EventArgs.Empty);
        MoveTo(x - grabbedAt);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (isScrubbing && Bar is { } bar)
            MoveTo(e.GetPosition(bar).X - grabbedAt);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!isScrubbing)
            return;
        isScrubbing = false;
        ScrubFinished?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Moves the middle of the thumb. <see cref="Track.ValueFromPoint"/> measures from where the thumb was last drawn, so
    /// it goes wrong when the mouse moves twice before that is brought up to date.
    /// </summary>
    internal void MoveTo(double x)
    {
        if (Bar is not { Thumb: { } thumb } bar)
            return;
        var fraction = Math.Clamp((x - thumb.ActualWidth / 2) / GetTravel(bar, thumb), 0, 1);
        var value = Minimum + fraction * (Maximum - Minimum);
        if (Math.Abs(value - SnapTo) < SnapFraction * (Maximum - Minimum))
            value = SnapTo;
        SetCurrentValue(ValueProperty, value);
    }

    private double GetCentre(Track bar, Thumb thumb) =>
        thumb.ActualWidth / 2 + (Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0) * GetTravel(bar, thumb);

    private static double GetTravel(Track bar, Thumb thumb) => Math.Max(1, bar.ActualWidth - thumb.ActualWidth);
}
