using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using NAudioDrumMachine.Engine;

namespace NAudioDrumMachine.Controls;

/// <summary>Numbers the steps above a <see cref="StepGrid"/>, with a marker to drag to where the pattern ends.</summary>
public class LengthMarker : FrameworkElement
{
    public static readonly DependencyProperty LengthProperty = DependencyProperty.Register(
        nameof(Length), typeof(int), typeof(LengthMarker),
        new FrameworkPropertyMetadata(DrumPattern.Steps, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private const double MarkerWidth = 11;
    private static readonly Brush Gold = MakeBrush(0xD9, 0xB4, 0x5F);
    private static readonly Brush Number = MakeBrush(0x9A, 0x96, 0xA0);
    private static readonly Typeface Font = new("Segoe UI");

    private double grabbedAt;

    public LengthMarker() => Cursor = Cursors.SizeWE;

    /// <summary>How many steps the pattern has.</summary>
    public int Length
    {
        get => (int)GetValue(LengthProperty);
        set => SetValue(LengthProperty, value);
    }

    private double StepWidth => ActualWidth / DrumPattern.Steps;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // Picking up the marker doesn't move it, but clicking anywhere else brings it there.
        var x = e.GetPosition(this).X;
        var distance = Length * StepWidth - x;
        grabbedAt = distance is >= -MarkerWidth / 2 and <= MarkerWidth * 1.5 ? distance : 0;
        CaptureMouse();
        MoveTo(x);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured)
            MoveTo(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnRender(DrawingContext dc)
    {
        // Makes the gaps respond to the mouse too.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        for (var step = 0; step < DrumPattern.Steps; step++)
        {
            var text = new FormattedText((step + 1).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Font, 10, Number, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.PushOpacity(step < Length ? 1 : 0.4);
            dc.DrawText(text, new Point((step + 0.5) * StepWidth - text.Width / 2, (ActualHeight - text.Height) / 2));
            dc.Pop();
        }
        // A flag with its straight edge where the pattern ends.
        var end = Length * StepWidth - 1;
        var flag = new StreamGeometry();
        using (var shape = flag.Open())
        {
            shape.BeginFigure(new Point(end, 2), true, true);
            shape.LineTo(new Point(end, ActualHeight), true, false);
            shape.LineTo(new Point(end - 2, ActualHeight), true, false);
            shape.LineTo(new Point(end - 2, 12), true, false);
            shape.LineTo(new Point(end - MarkerWidth, 7), true, false);
            shape.LineTo(new Point(end - 2, 2), true, false);
        }
        dc.DrawGeometry(Gold, null, flag);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void MoveTo(double x)
    {
        if (StepWidth > 0)
            SetCurrentValue(LengthProperty, Math.Clamp((int)Math.Round((x + grabbedAt) / StepWidth), 1, DrumPattern.Steps));
    }

    private static SolidColorBrush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Lets a screen reader read the length and change it, as it would a slider.</summary>
    private sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        public Peer(LengthMarker owner)
            : base(owner)
        {
        }

        public double Value => Marker.Length;

        public double Minimum => 1;

        public double Maximum => DrumPattern.Steps;

        public double SmallChange => 1;

        public double LargeChange => 4;

        public bool IsReadOnly => false;

        private LengthMarker Marker => (LengthMarker)Owner;

        public void SetValue(double value) => Marker.SetCurrentValue(LengthProperty, (int)Math.Clamp(Math.Round(value), Minimum, Maximum));

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(LengthMarker);

        protected override bool IsControlElementCore() => true;
    }
}
