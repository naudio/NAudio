using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NAudioDrumMachine.Engine;
using NAudioDrumMachine.ViewModels;

namespace NAudioDrumMachine.Controls;

/// <summary>
/// The pattern, with a row for each pad and a column for each step. Click or drag to add and
/// remove hits, and right-click for accents. The arrow keys move a cursor, Enter adds or
/// removes a hit and Shift+Enter an accent.
/// </summary>
public class StepGrid : FrameworkElement
{
    public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(
        nameof(Pattern), typeof(DrumPattern), typeof(StepGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PadsProperty = DependencyProperty.Register(
        nameof(Pads), typeof(IReadOnlyList<PadViewModel>), typeof(StepGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CurrentStepProperty = DependencyProperty.Register(
        nameof(CurrentStep), typeof(int), typeof(StepGrid),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush Beat = MakeBrush(0xFF, 0x34, 0x32, 0x38);
    private static readonly Brush OffBeat = MakeBrush(0xFF, 0x28, 0x26, 0x2B);
    private static readonly Brush Playhead = MakeBrush(0x30, 0xFF, 0xFF, 0xFF);
    private static readonly Pen AccentPen = MakePen(Brushes.White, 1.5);
    private static readonly Pen CursorPen = MakePen(MakeBrush(0xFF, 0xD9, 0xB4, 0x5F), 2);

    private byte painting;
    private int cursorPad;
    private int cursorStep;

    public StepGrid()
    {
        Focusable = true;
        FocusVisualStyle = null; // the cursor shows it instead
        Cursor = Cursors.Hand;
    }

    public DrumPattern? Pattern
    {
        get => (DrumPattern?)GetValue(PatternProperty);
        set => SetValue(PatternProperty, value);
    }

    public IReadOnlyList<PadViewModel>? Pads
    {
        get => (IReadOnlyList<PadViewModel>?)GetValue(PadsProperty);
        set => SetValue(PadsProperty, value);
    }

    /// <summary>The step that is playing, or -1.</summary>
    public int CurrentStep
    {
        get => (int)GetValue(CurrentStepProperty);
        set => SetValue(CurrentStepProperty, value);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (Pattern == null || e.ChangedButton is not (MouseButton.Left or MouseButton.Right))
            return;
        Focus();
        (cursorPad, cursorStep) = CellAt(e.GetPosition(this));
        // Dragging paints the same thing on to the other steps.
        painting = Toggled(Pattern[cursorPad, cursorStep], e.ChangedButton == MouseButton.Right);
        Paint(cursorPad, cursorStep, painting);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured)
            return;
        var (pad, step) = CellAt(e.GetPosition(this));
        if ((pad, step) != (cursorPad, cursorStep))
            Paint(pad, step, painting);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released)
            ReleaseMouseCapture();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var (pad, step) = (cursorPad, cursorStep);
        switch (e.Key)
        {
            case Key.Left:
                step--;
                break;
            case Key.Right:
                step++;
                break;
            case Key.Up:
                pad--;
                break;
            case Key.Down:
                pad++;
                break;
            case Key.Enter when Pattern != null:
                Paint(pad, step, Toggled(Pattern[pad, step], Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)));
                break;
            default:
                return;
        }
        cursorPad = Math.Clamp(pad, 0, DrumPattern.Pads - 1);
        cursorStep = Math.Clamp(step, 0, DrumPattern.Steps - 1);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        // Makes the gaps respond to the mouse too.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Pattern == null || Pads == null)
            return;
        var width = ActualWidth / DrumPattern.Steps;
        var height = ActualHeight / DrumPattern.Pads;
        for (var step = 0; step < DrumPattern.Steps; step++)
        {
            for (var pad = 0; pad < DrumPattern.Pads; pad++)
            {
                var cell = new Rect(step * width + 1.5, pad * height + 1.5, Math.Max(0, width - 3), Math.Max(0, height - 3));
                var velocity = Pattern[pad, step];
                dc.DrawRoundedRectangle(step / 4 % 2 == 0 ? Beat : OffBeat, null, cell, 3, 3);
                if (velocity > 0)
                {
                    var isAccent = velocity > DrumPattern.NormalHit;
                    dc.PushOpacity(isAccent ? 1 : 0.8);
                    dc.DrawRoundedRectangle(Pads[pad].Colour, isAccent ? AccentPen : null, cell, 3, 3);
                    dc.Pop();
                }
                if (step == CurrentStep)
                    dc.DrawRoundedRectangle(Playhead, null, cell, 3, 3);
                if (IsKeyboardFocused && pad == cursorPad && step == cursorStep)
                    dc.DrawRoundedRectangle(null, CursorPen, cell, 3, 3);
            }
        }
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static byte Toggled(byte velocity, bool accent)
    {
        if (accent)
            return velocity > DrumPattern.NormalHit ? DrumPattern.NormalHit : DrumPattern.Accent;
        return velocity > 0 ? (byte)0 : DrumPattern.NormalHit;
    }

    private void Paint(int pad, int step, byte velocity)
    {
        (cursorPad, cursorStep) = (pad, step);
        Pattern![pad, step] = velocity;
        InvalidateVisual();
    }

    private (int Pad, int Step) CellAt(Point point) => (
        Math.Clamp((int)(point.Y / ActualHeight * DrumPattern.Pads), 0, DrumPattern.Pads - 1),
        Math.Clamp((int)(point.X / ActualWidth * DrumPattern.Steps), 0, DrumPattern.Steps - 1));

    private static SolidColorBrush MakeBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen MakePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    /// <summary>Tells a screen reader what is under the cursor.</summary>
    private sealed class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer
    {
        public Peer(StepGrid owner)
            : base(owner)
        {
        }

        protected override string GetClassNameCore() => nameof(StepGrid);

        protected override bool IsControlElementCore() => true;

        protected override string GetItemStatusCore()
        {
            var grid = (StepGrid)Owner;
            if (grid.Pattern == null || grid.Pads == null)
                return "";
            var hit = grid.Pattern[grid.cursorPad, grid.cursorStep] switch
            {
                0 => "empty",
                > DrumPattern.NormalHit => "accent",
                _ => "hit",
            };
            return string.Create(CultureInfo.CurrentCulture, $"{grid.Pads[grid.cursorPad].Name}, step {grid.cursorStep + 1}, {hit}");
        }
    }
}
