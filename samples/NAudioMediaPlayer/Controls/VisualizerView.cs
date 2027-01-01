using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer.Controls;

/// <summary>
/// Shows the visuals. Its data context is a <see cref="VisualizerViewModel"/>. The pictures are smaller than the screen, and
/// drawn on another thread, so that a big window doesn't slow down the controls.
/// </summary>
public sealed class VisualizerView : FrameworkElement
{
    private const int MostRows = 360;
    private const int MostPixels = MostRows * 640;

    /// <summary>A little under a sixtieth, so that a 60 Hz screen gets a new picture every time.</summary>
    private const double ShortestSeconds = 0.0145;

    private WriteableBitmap? bitmap;
    private Task<uint[]>? drawing;
    private long lastStart;

    public VisualizerView()
    {
        IsVisibleChanged += (_, _) =>
        {
            CompositionTarget.Rendering -= OnRendering;
            if (IsVisible)
                CompositionTarget.Rendering += OnRendering;
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        // This is also what the mouse can click on.
        dc.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
        if (bitmap != null)
            dc.DrawImage(bitmap, new Rect(RenderSize));
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (drawing is { IsCompleted: false })
            return;
        if (drawing is { } finished)
        {
            drawing = null;
            var pixels = finished.GetAwaiter().GetResult();
            // The size could have changed while it was being drawn.
            if (bitmap != null && pixels.Length == bitmap.PixelWidth * bitmap.PixelHeight)
                bitmap.WritePixels(new Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight), pixels, bitmap.PixelWidth * 4, 0);
        }
        var elapsed = Stopwatch.GetElapsedTime(lastStart).TotalSeconds;
        if (elapsed < ShortestSeconds || DataContext is not VisualizerViewModel visualizer)
            return;
        lastStart = Stopwatch.GetTimestamp();
        var (width, height) = FindSize();
        if (bitmap?.PixelWidth != width || bitmap.PixelHeight != height)
        {
            bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            InvalidateVisual();
        }
        drawing = Task.Run(visualizer.Prepare(Math.Min(elapsed, 0.1), width, height));
    }

    private (int Width, int Height) FindSize()
    {
        var (width, height) = (Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
        var scale = Math.Min(1, Math.Min(MostRows / height, Math.Sqrt(MostPixels / (width * height))));
        return (Math.Max(16, (int)(width * scale)), Math.Max(16, (int)(height * scale)));
    }
}
