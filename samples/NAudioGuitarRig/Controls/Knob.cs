using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NAudioGuitarRig.Controls;

/// <summary>
/// A rotary knob. Drag up or down (hold Shift for fine control), use the mouse wheel or
/// the arrow keys, or double-click to go back to <see cref="DefaultValue"/>.
/// </summary>
public class Knob : RangeBase
{
    private const double SweepDegrees = 270;

    public static readonly DependencyProperty DefaultValueProperty = DependencyProperty.Register(
        nameof(DefaultValue), typeof(double), typeof(Knob), new PropertyMetadata(0.0));

    public static readonly DependencyProperty CapBrushProperty = DependencyProperty.Register(
        nameof(CapBrush), typeof(Brush), typeof(Knob),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkBrushProperty = DependencyProperty.Register(
        nameof(MarkBrush), typeof(Brush), typeof(Knob),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private Point lastDrag;
    private double dragPosition;

    public Knob()
    {
        Focusable = true;
        FocusVisualStyle = null; // drawn as a ring instead
        Cursor = Cursors.SizeNS;
    }

    public double DefaultValue
    {
        get => (double)GetValue(DefaultValueProperty);
        set => SetValue(DefaultValueProperty, value);
    }

    public Brush CapBrush
    {
        get => (Brush)GetValue(CapBrushProperty);
        set => SetValue(CapBrushProperty, value);
    }

    /// <summary>The colour of the scale around the knob.</summary>
    public Brush MarkBrush
    {
        get => (Brush)GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    /// <summary>How far to drag to go from minimum to maximum.</summary>
    protected virtual double DragPixels => 180;

    protected double Position
    {
        get => Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0;
        set => SetCurrentValue(ValueProperty, Minimum + Math.Clamp(value, 0, 1) * (Maximum - Minimum));
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
    }

    protected override void OnMinimumChanged(double oldMinimum, double newMinimum) => InvalidateVisual();

    protected override void OnMaximumChanged(double oldMaximum, double newMaximum) => InvalidateVisual();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (e.ClickCount == 2)
        {
            SetCurrentValue(ValueProperty, DefaultValue);
        }
        else
        {
            lastDrag = e.GetPosition(this);
            dragPosition = Position;
            CaptureMouse();
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured)
            return;
        var point = e.GetPosition(this);
        var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.2 : 1;
        dragPosition = Math.Clamp(dragPosition + (lastDrag.Y - point.Y) / DragPixels * fine, 0, 1);
        lastDrag = point;
        Position = dragPosition;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Position += Math.Sign(e.Delta) * 0.02;
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up or Key.Right:
                Position += 0.02;
                break;
            case Key.Down or Key.Left:
                Position -= 0.02;
                break;
            case Key.PageUp:
                Position += 0.1;
                break;
            case Key.PageDown:
                Position -= 0.1;
                break;
            case Key.Home:
                Position = 0;
                break;
            case Key.End:
                Position = 1;
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KnobAutomationPeer(this);

    protected override void OnRender(DrawingContext dc)
    {
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = Math.Min(ActualWidth, ActualHeight) / 2;
        if (radius <= 0)
            return;
        // Makes the whole square respond to the mouse.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        var markPen = new Pen(MarkBrush, Math.Max(1, radius * 0.05)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (var i = 0; i <= 10; i++)
        {
            var angle = Angle(i / 10.0);
            dc.DrawLine(markPen, At(centre, angle, radius * (i % 5 == 0 ? 0.84 : 0.89)), At(centre, angle, radius * 0.97));
        }

        // Soft shadow, skirt, cap and a highlight, lit from the top left.
        var body = radius * 0.76;
        dc.DrawEllipse(Shadow, null, new Point(centre.X + radius * 0.04, centre.Y + radius * 0.12), body * 1.12, body * 1.12);
        dc.DrawEllipse(CapBrush, new Pen(Edge, 1), centre, body, body);
        dc.DrawEllipse(SkirtShade, null, centre, body, body);
        dc.DrawEllipse(CapBrush, null, centre, body * 0.74, body * 0.74);
        dc.DrawEllipse(CapShine, null, centre, body * 0.74, body * 0.74);

        var pointerAngle = Angle(Position);
        var pointer = new Pen(Brushes.WhiteSmoke, Math.Max(1.5, radius * 0.09)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(pointer, At(centre, pointerAngle, body * 0.35), At(centre, pointerAngle, body * 0.92));

        if (IsKeyboardFocused)
            dc.DrawEllipse(null, new Pen(FocusRing, 1.5), centre, body + 1.5, body + 1.5);
    }

    private static readonly Brush Edge = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)));
    private static readonly Brush FocusRing = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD5, 0x6B)));

    private static readonly Brush Shadow = Frozen(new RadialGradientBrush(
        new GradientStopCollection
        {
            new(Color.FromArgb(0xA0, 0, 0, 0), 0.7),
            new(Colors.Transparent, 1),
        }));

    private static readonly Brush SkirtShade = Frozen(new LinearGradientBrush(
        Color.FromArgb(0x40, 255, 255, 255), Color.FromArgb(0x70, 0, 0, 0), new Point(0.2, 0), new Point(0.8, 1)));

    private static readonly Brush CapShine = Frozen(new RadialGradientBrush(
        Color.FromArgb(0x60, 255, 255, 255), Color.FromArgb(0x10, 0, 0, 0))
    { GradientOrigin = new Point(0.35, 0.25), Center = new Point(0.4, 0.35), RadiusX = 0.7, RadiusY = 0.7 });

    private static double Angle(double position) => (position * SweepDegrees - SweepDegrees / 2 - 90) * Math.PI / 180;

    private static Point At(Point centre, double angle, double radius) =>
        new(centre.X + Math.Cos(angle) * radius, centre.Y + Math.Sin(angle) * radius);

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private sealed class KnobAutomationPeer : RangeBaseAutomationPeer
    {
        public KnobAutomationPeer(Knob owner)
            : base(owner)
        {
        }

        protected override string GetClassNameCore() => nameof(Knob);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetItemStatusCore() => ((Knob)Owner).Value.ToString("0.0", CultureInfo.CurrentCulture);
    }
}
