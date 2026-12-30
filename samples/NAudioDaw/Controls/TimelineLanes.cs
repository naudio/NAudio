using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NAudioDaw.Engine;
using NAudioDaw.ViewModels;

namespace NAudioDaw.Controls;

/// <summary>Draws the clips, and lets the mouse move, copy, trim and fade them.</summary>
public sealed class TimelineLanes : TimelineElement
{
    public const double TrackHeight = 92;

    private const double Gap = 3;
    private const double NameHeight = 17;
    private const double EdgeReach = 6;
    private const double DragThreshold = 3;

    private static readonly Brush Back = MakeBrush(0x17, 0x16, 0x19);
    private static readonly Brush Label = MakeBrush(0x12, 0x11, 0x13);
    private static readonly Brush Missing = MakeBrush(0xE0, 0x50, 0x3F);
    private static readonly Brush Hint = MakeBrush(0x8C, 0x86, 0x7E);
    private static readonly Brush Recording = MakeBrush(0xE8, 0x5A, 0x50);
    private static readonly Brush Loop = MakeBrush(0xD9, 0xB4, 0x5F, 0x16);
    private static readonly Pen LoopEdge = MakePen(MakeBrush(0xD9, 0xB4, 0x5F, 0x90));
    private static readonly Pen BarLine = MakePen(MakeBrush(0x3E, 0x3B, 0x42));
    private static readonly Pen BeatLine = MakePen(MakeBrush(0x25, 0x23, 0x28));
    private static readonly Pen TrackLine = MakePen(MakeBrush(0x3A, 0x37, 0x3A));
    private static readonly Pen FadeLine = MakePen(MakeBrush(0xFF, 0xFF, 0xFF, 0xB0), 1.2);
    private static readonly Pen Selected = MakePen(Brushes.White, 1.6);
    private static readonly Pen DropLine = MakePen(Brushes.White, 2);

    private Drag? drag;
    private Point? dropPoint;

    /// <summary>A clip has been double-clicked, and is selected.</summary>
    public event Action? RenameRequested;

    /// <summary>What to snap to now. Holding Alt turns it off.</summary>
    public static GridSize GetGrid(StudioViewModel studio) =>
        Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) ? GridSize.Off : studio.Grid;

    /// <summary>Shows where files would go if they were dropped here.</summary>
    public void ShowDrop(Point? point)
    {
        dropPoint = point;
        InvalidateVisual();
    }

    /// <summary>The place and track under a point. There is no track below the last one.</summary>
    public (long Frame, Guid? Track) FindDrop(Point point)
    {
        var index = (int)(point.Y / TrackHeight);
        return (new TimeGrid(Studio!.Project).Snap(Studio.View.ToFrame(point.X), GetGrid(Studio)),
            index < Studio.Project.Tracks.Length ? Studio.Project.Tracks[index].Id : null);
    }

    /// <summary>Puts things back as they were before the drag.</summary>
    /// <returns>False if nothing was being dragged.</returns>
    public bool CancelDrag()
    {
        if (drag == null)
            return false;
        var hadMoved = drag.HasMoved;
        drag = null;
        ReleaseMouseCapture();
        if (hadMoved)
            Studio?.CancelDrag();
        return true;
    }

    /// <summary>Ctrl or Alt has been pressed or let go, which can change what a drag does.</summary>
    public void UpdateDrag()
    {
        if (drag is { HasMoved: true })
            DragTo(drag.To);
    }

    protected override void Connect(StudioViewModel studio)
    {
        base.Connect(studio);
        studio.Waveforms.Changed += InvalidateVisual;
    }

    protected override void Disconnect(StudioViewModel studio)
    {
        base.Disconnect(studio);
        studio.Waveforms.Changed -= InvalidateVisual;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (Studio is { } studio)
            studio.View.Width = ActualWidth;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (Studio is not { } studio)
            return;
        var point = e.GetPosition(this);
        if (Find(point) is { } hit)
        {
            studio.SelectedClipId = hit.Clip.Id;
            if (e.ClickCount == 2 && hit.Part == ClipPart.Body)
            {
                e.Handled = true;
                RenameRequested?.Invoke();
                return;
            }
            drag = new Drag(hit.Clip.Id, hit.Part, point, studio.View.ToFrame(point.X));
            CaptureMouse();
        }
        else
        {
            studio.SelectedClipId = null;
            studio.Seek(FindDrop(point).Frame);
        }
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (Studio is { } studio && drag == null)
            studio.SelectedClipId = Find(e.GetPosition(this))?.Clip.Id;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        if (Studio is not { } studio)
            return;
        if (drag == null)
        {
            Cursor = Find(point)?.Part switch
            {
                ClipPart.Body => Cursors.SizeAll,
                ClipPart.Start or ClipPart.End => Cursors.SizeWE,
                ClipPart.FadeIn or ClipPart.FadeOut => Cursors.Hand,
                _ => Cursors.Arrow,
            };
            return;
        }
        if (drag.HasMoved || (point - drag.From).Length >= DragThreshold)
            DragTo(point);
    }

    protected override void OnKeyUp(KeyEventArgs e) => UpdateDrag();

    private void DragTo(Point point)
    {
        if (Studio is not { } studio || drag == null)
            return;
        drag.HasMoved = true;
        drag.To = point;
        if (point.X < 0 || point.X > ActualWidth)
            studio.View.Scroll += point.X < 0 ? -20 : 20;
        var (clip, part, _, fromFrame) = drag;
        var by = studio.View.ToFrame(point.X) - fromFrame;
        // A drag that is mostly up or down shouldn't also nudge the clip along.
        var grid = GetGrid(studio);
        if (part == ClipPart.Body && Math.Abs(point.X - drag.From.X) < DragThreshold)
            (by, grid) = (0, GridSize.Off);
        var tracks = studio.Project.Tracks;
        var track = tracks[(int)Math.Clamp(point.Y / TrackHeight, 0, tracks.Length - 1)].Id;
        // Holding Ctrl leaves the original behind.
        drag.IsCopying = part == ClipPart.Body && Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        Guid? copy = drag.IsCopying ? drag.Copy : null;
        studio.PreviewDrag(p => p.DragClip(clip, part, by, grid, track, copy));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var ended = drag;
        drag = null;
        ReleaseMouseCapture();
        if (ended is { HasMoved: true } && Studio is { } studio)
        {
            studio.CommitDrag(ended.Part switch
            {
                _ when ended.IsCopying => "Copy clip",
                ClipPart.Body => "Move clip",
                ClipPart.Start or ClipPart.End => "Trim clip",
                _ => "Change fade",
            });
            if (studio.Project.FindClip(ended.Copy) != null)
                studio.SelectedClipId = ended.Copy;
        }
    }

    /// <summary>Something else, such as another window, has taken the mouse.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e) => CancelDrag();

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(RenderSize));
        if (Studio is not { } studio)
            return;
        DrawGrid(dc, studio);
        var tracks = studio.Project.Tracks;
        var anySoloed = tracks.Any(t => t.IsSoloed);
        for (var i = 0; i < tracks.Length; i++)
        {
            var isSilent = anySoloed ? !tracks[i].IsSoloed : tracks[i].IsMuted;
            dc.PushOpacity(isSilent ? 0.4 : 1);
            foreach (var clip in tracks[i].Clips)
                DrawClip(dc, studio, clip, i);
            dc.Pop();
            foreach (var (track, clip, findPeak) in studio.GetRecordingProgress())
            {
                if (track == tracks[i].Id)
                    DrawRecording(dc, studio.View, clip, findPeak, i);
            }
            var y = (i + 1) * TrackHeight - 0.5;
            dc.DrawLine(TrackLine, new Point(0, y), new Point(ActualWidth, y));
        }
        if (studio.IsLooping && studio.LoopRange is { } range)
        {
            var (left, right) = (Math.Max(-10, studio.View.ToX(range.Start)), Math.Min(ActualWidth + 10, studio.View.ToX(range.End)));
            if (right > left)
            {
                dc.DrawRectangle(Loop, null, new Rect(left, 0, right - left, ActualHeight));
                dc.DrawLine(LoopEdge, new Point(left, 0), new Point(left, ActualHeight));
                dc.DrawLine(LoopEdge, new Point(right, 0), new Point(right, ActualHeight));
            }
        }
        if (tracks.IsEmpty && dropPoint == null)
        {
            var hint = MakeText("Drop audio files here", 18, Hint);
            dc.DrawText(hint, new Point((ActualWidth - hint.Width) / 2, ActualHeight * 0.4));
        }
        if (dropPoint is { } point)
        {
            var x = studio.View.ToX(FindDrop(point).Frame);
            var top = Math.Min((int)(point.Y / TrackHeight), studio.Project.Tracks.Length) * TrackHeight;
            dc.DrawLine(DropLine, new Point(x, top), new Point(x, top + TrackHeight));
        }
    }

    private void DrawGrid(DrawingContext dc, StudioViewModel studio)
    {
        var grid = new TimeGrid(studio.Project);
        var step = grid.FramesPerBeat;
        var beatsPerLine = 1L;
        if (step / studio.View.FramesPerPixel < 12)
            beatsPerLine = grid.BeatsPerBar;
        while (beatsPerLine * step / studio.View.FramesPerPixel < 12)
            beatsPerLine *= 2;
        for (var beat = (long)(studio.View.ToFrame(0) / step) / beatsPerLine * beatsPerLine; ; beat += beatsPerLine)
        {
            var x = Math.Round(studio.View.ToX(beat * step)) + 0.5;
            if (x > ActualWidth)
                break;
            dc.DrawLine(beat % grid.BeatsPerBar == 0 ? BarLine : BeatLine, new Point(x, 0), new Point(x, ActualHeight));
        }
    }

    private void DrawClip(DrawingContext dc, StudioViewModel studio, Clip clip, int track)
    {
        var box = GetBox(studio.View, clip, track);
        if (box.Right < 0 || box.Left > ActualWidth)
            return;
        // Clips can be millions of pixels long when zoomed in, which is too much for WPF.
        var visible = Rect.Intersect(box, new Rect(-10, box.Top, ActualWidth + 20, box.Height));
        var colour = TrackViewModel.GetColour(track);
        var waveform = studio.Waveforms.Find(studio.GetFullPath(clip), out var hasFailed);

        dc.PushOpacity(0.22);
        dc.DrawRoundedRectangle(hasFailed ? Missing : colour, null, visible, 3, 3);
        dc.Pop();
        dc.DrawRoundedRectangle(hasFailed ? Missing : colour, null, new Rect(visible.X, visible.Y, visible.Width, NameHeight), 3, 3);
        if (waveform != null)
            DrawWaveform(dc, studio.View, clip, waveform.Find, colour, visible, box.Top + NameHeight, box.Height - NameHeight);
        DrawFades(dc, studio.View, clip, box);
        if (clip.Id == studio.SelectedClipId)
            dc.DrawRoundedRectangle(null, Selected, visible, 3, 3);

        var left = Math.Max(visible.Left, 0) + 9;
        if (box.Right - left < 24)
            return;
        var gain = clip.GainDb == 0 ? "" : $"  {KnobViewModel.FormatDecibels(clip.GainDb)}";
        var name = MakeText(clip.DisplayName + gain + (hasFailed ? "  (can't be read)" : ""), 11, Label);
        name.MaxTextWidth = box.Right - left - 9;
        name.MaxLineCount = 1;
        name.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(name, new Point(left, box.Top + 0.5));
    }

    private void DrawRecording(DrawingContext dc, TimeView view, Clip clip, Func<long, long, Peak> findPeak, int track)
    {
        var box = GetBox(view, clip, track);
        var visible = Rect.Intersect(box, new Rect(-10, box.Top, ActualWidth + 20, box.Height));
        if (visible.IsEmpty)
            return;
        dc.PushOpacity(0.3);
        dc.DrawRoundedRectangle(Recording, null, visible, 3, 3);
        dc.Pop();
        DrawWaveform(dc, view, clip, findPeak, Recording, visible, box.Top + NameHeight, box.Height - NameHeight);
    }

    /// <summary>As it will sound, with the gain and fades.</summary>
    private static void DrawWaveform(DrawingContext dc, TimeView view, Clip clip, Func<long, long, Peak> findPeak, Brush colour, Rect visible, double top, double height)
    {
        var first = (int)Math.Floor(Math.Max(visible.Left, 0));
        var count = (int)Math.Ceiling(visible.Right) - first;
        if (count < 1)
            return;
        var gain = Math.Pow(10, clip.GainDb / 20);
        var middle = top + height / 2;
        var bottoms = new Point[count];
        var shape = new StreamGeometry();
        using (var context = shape.Open())
        {
            context.BeginFigure(new Point(first, middle), true, true);
            for (var i = 0; i < count; i++)
            {
                var from = (long)((first + i + view.Scroll) * view.FramesPerPixel) - clip.Start;
                var to = Math.Min(clip.Length, from + (long)view.FramesPerPixel);
                from = Math.Max(0, from);
                var peak = from < to ? findPeak(clip.Offset + from, clip.Offset + to) : default;
                var scale = gain * GetFade(clip, (from + to) / 2) * height / 2;
                context.LineTo(new Point(first + i, middle - Math.Clamp(peak.High * scale, -height / 2, height / 2) - 0.4), true, false);
                bottoms[i] = new Point(first + i, middle - Math.Clamp(peak.Low * scale, -height / 2, height / 2) + 0.4);
            }
            Array.Reverse(bottoms);
            context.PolyLineTo(bottoms, true, false);
        }
        shape.Freeze();
        dc.DrawGeometry(colour, null, shape);
    }

    private static double GetFade(Clip clip, long at) =>
        (at < clip.FadeIn ? (double)at / clip.FadeIn : 1) * (clip.Length - at < clip.FadeOut ? (double)(clip.Length - at) / clip.FadeOut : 1);

    private static void DrawFades(DrawingContext dc, TimeView view, Clip clip, Rect box)
    {
        var (fadeIn, fadeOut) = (view.ToX(clip.Start + clip.FadeIn), view.ToX(clip.End - clip.FadeOut));
        var top = box.Top + NameHeight;
        if (clip.FadeIn > 0)
            dc.DrawLine(FadeLine, new Point(box.Left, box.Bottom), new Point(fadeIn, top));
        if (clip.FadeOut > 0)
            dc.DrawLine(FadeLine, new Point(fadeOut, top), new Point(box.Right, box.Bottom));
        if (!HasFadeHandles(box))
            return;
        foreach (var x in new[] { fadeIn, fadeOut })
            dc.DrawEllipse(Brushes.White, null, new Point(Math.Clamp(x, box.Left + 4, box.Right - 4), top), 3, 3);
    }

    private static bool HasFadeHandles(Rect box) => box.Width > 40;

    private static Rect GetBox(TimeView view, Clip clip, int track)
    {
        var left = view.ToX(clip.Start);
        return new Rect(left, track * TrackHeight + Gap, Math.Max(2, view.ToX(clip.End) - left), TrackHeight - Gap * 2 - 1);
    }

    /// <summary>Later clips are drawn over earlier ones, so they are found first.</summary>
    private (Clip Clip, ClipPart Part)? Find(Point point)
    {
        var index = (int)(point.Y / TrackHeight);
        if (Studio is not { } studio || point.Y < 0 || index >= studio.Project.Tracks.Length)
            return null;
        foreach (var clip in studio.Project.Tracks[index].Clips.Reverse())
        {
            var box = GetBox(studio.View, clip, index);
            if (point.X < box.Left - 2 || point.X > box.Right + 2)
                continue;
            if (HasFadeHandles(box) && Math.Abs(point.Y - box.Top - NameHeight) <= EdgeReach)
            {
                if (Math.Abs(point.X - Math.Max(studio.View.ToX(clip.Start + clip.FadeIn), box.Left + 4)) <= EdgeReach)
                    return (clip, ClipPart.FadeIn);
                if (Math.Abs(point.X - Math.Min(studio.View.ToX(clip.End - clip.FadeOut), box.Right - 4)) <= EdgeReach)
                    return (clip, ClipPart.FadeOut);
            }
            // There is always some of the middle left to move a short clip by.
            var reach = Math.Min(EdgeReach, box.Width / 4);
            if (point.X < box.Left + reach)
                return (clip, ClipPart.Start);
            return (clip, point.X > box.Right - reach ? ClipPart.End : ClipPart.Body);
        }
        return null;
    }

    private sealed record Drag(Guid Clip, ClipPart Part, Point From, long FromFrame)
    {
        public bool HasMoved { get; set; }

        public Point To { get; set; }

        public bool IsCopying { get; set; }

        /// <summary>The ID that a copy will have.</summary>
        public Guid Copy { get; } = Guid.NewGuid();
    }
}
