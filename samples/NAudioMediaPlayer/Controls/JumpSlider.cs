using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NAudioMediaPlayer.Controls;

/// <summary>A slider that jumps to wherever it is clicked, and can then be dragged from there.</summary>
public sealed class JumpSlider : Slider
{
    public static readonly DependencyProperty GrooveProperty = DependencyProperty.Register(nameof(Groove), typeof(Brush), typeof(JumpSlider));

    private bool isScrubbing;
    private double grabbedAt;

    public JumpSlider() => Focusable = false;

    /// <summary>The mouse has gone down on it.</summary>
    public event EventHandler? ScrubStarted;

    /// <summary>The mouse has let go.</summary>
    public event EventHandler? ScrubFinished;

    /// <summary>What to paint behind the thumb.</summary>
    public Brush? Groove
    {
        get => (Brush?)GetValue(GrooveProperty);
        set => SetValue(GrooveProperty, value);
    }

    /// <summary>Whether the groove goes from green, through yellow, to red as the value goes up.</summary>
    public bool IsColored { get; set; }

    /// <summary>A value that is easy to go back to, such as the middle.</summary>
    public double SnapTo { get; set; } = double.NaN;

    /// <summary>How close the value has to be to that.</summary>
    public double SnapDistance { get; set; }

    private Track? Bar => GetTemplateChild("PART_Track") as Track;

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        PaintGroove();
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        PaintGroove();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Bar is not { Thumb: { } thumb } bar || !CaptureMouse())
            return;
        e.Handled = true;
        var x = GetPosition(e, bar);
        // If the thumb is grabbed off its centre, keep it there rather than moving it.
        var offset = x - GetCentre(bar, thumb);
        grabbedAt = Math.Abs(offset) <= GetLength(thumb) / 2 ? offset : 0;
        isScrubbing = true;
        ScrubStarted?.Invoke(this, EventArgs.Empty);
        MoveTo(x - grabbedAt);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (isScrubbing && Bar is { } bar)
            MoveTo(GetPosition(e, bar) - grabbedAt);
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
        var fraction = Math.Clamp((x - GetLength(thumb) / 2) / GetTravel(bar, thumb), 0, 1);
        var value = Minimum + fraction * (Maximum - Minimum);
        if (Math.Abs(value - SnapTo) < SnapDistance)
            value = SnapTo;
        SetCurrentValue(ValueProperty, value);
    }

    private void PaintGroove()
    {
        if (!IsColored || Maximum <= Minimum)
            return;
        var level = Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1);
        // Yellow is red and green together.
        var (red, green) = (Math.Min(1, level * 2), Math.Min(1, 2 - level * 2));
        // Darker at one side, so that it looks sunk into the metal.
        var brush = new LinearGradientBrush(GetColor(0.55), GetColor(0.9), Orientation == Orientation.Horizontal ? 90 : 0);
        brush.Freeze();
        SetCurrentValue(GrooveProperty, brush);

        Color GetColor(double brightness) => Color.FromRgb((byte)(235 * red * brightness), (byte)(205 * green * brightness), (byte)(45 * brightness));
    }

    private double GetCentre(Track bar, Thumb thumb) =>
        GetLength(thumb) / 2 + (Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0) * GetTravel(bar, thumb);

    private double GetTravel(Track bar, Thumb thumb) => Math.Max(1, GetLength(bar) - GetLength(thumb));

    /// <summary>The distance from the end with the lowest value, which is the left or the bottom.</summary>
    private double GetPosition(MouseEventArgs e, Track bar) =>
        Orientation == Orientation.Horizontal ? e.GetPosition(bar).X : bar.ActualHeight - e.GetPosition(bar).Y;

    private double GetLength(FrameworkElement element) => Orientation == Orientation.Horizontal ? element.ActualWidth : element.ActualHeight;
}
