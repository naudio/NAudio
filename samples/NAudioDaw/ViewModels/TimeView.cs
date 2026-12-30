using System;
using NAudioSamples.Shared;

namespace NAudioDaw.ViewModels;

/// <summary>Which part of the timeline is showing, and how far it is zoomed in.</summary>
public sealed class TimeView : ObservableObject
{
    private const double ClosestZoom = Engine.WaveformPeaks.FinestFrames;
    private const double FurthestZoom = 65536;

    private double framesPerPixel = 512;
    private double scroll;
    private double width = 1;
    private long length;

    /// <summary>Raised after any of the others change.</summary>
    public event Action? Changed;

    public double FramesPerPixel => framesPerPixel;

    /// <summary>The number of pixels hidden to the left. It is always whole, so that waveforms don't shimmer as they scroll.</summary>
    public double Scroll
    {
        get => scroll;
        set => Update(framesPerPixel, value);
    }

    /// <summary>There is always half a window of space after the last clip.</summary>
    public double MaximumScroll => Math.Max(scroll, Math.Round(length / framesPerPixel - width / 2));

    public double Width
    {
        get => width;
        set
        {
            width = Math.Max(1, value);
            Update(framesPerPixel, scroll);
        }
    }

    /// <summary>The length of the project, in frames.</summary>
    public long Length
    {
        get => length;
        set
        {
            length = value;
            Update(framesPerPixel, scroll);
        }
    }

    public double ToX(double frame) => frame / framesPerPixel - scroll;

    public long ToFrame(double x) => Math.Max(0, (long)Math.Round((x + scroll) * framesPerPixel));

    /// <summary>Zooms in if the factor is more than 1, keeping what is at one place where it is.</summary>
    public void Zoom(double factor, double x)
    {
        var frame = (x + scroll) * framesPerPixel;
        var zoomed = Math.Clamp(framesPerPixel / factor, ClosestZoom, FurthestZoom);
        Update(zoomed, frame / zoomed - x);
    }

    /// <summary>Shows the whole project.</summary>
    public void Fit() => Update(Math.Clamp(length * 1.05 / width, ClosestZoom, FurthestZoom), 0);

    private void Update(double newZoom, double newScroll)
    {
        framesPerPixel = newZoom;
        scroll = Math.Max(0, Math.Round(newScroll));
        Notify("");
        Changed?.Invoke();
    }
}
