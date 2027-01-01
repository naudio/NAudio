using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NAudioMediaPlayer.ViewModels;

namespace NAudioMediaPlayer.Controls;

/// <summary>A small spectrum analyzer, made of blocks like the one on a hi-fi. Its data context is the player.</summary>
public sealed class SpectrumView : FrameworkElement
{
    private const double BlockHeight = 2;
    private const double Gap = 1;

    private static readonly Brush PeakBrush = MakeBrush(0xC8, 0xD4, 0xE0);

    private readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private long lastUpdate = Stopwatch.GetTimestamp();

    public SpectrumView()
    {
        timer.Tick += (_, _) => Advance();
        IsVisibleChanged += (_, _) => timer.IsEnabled = IsVisible;
    }

    private void Advance()
    {
        var elapsed = Math.Min(0.2, Stopwatch.GetElapsedTime(lastUpdate).TotalSeconds);
        lastUpdate = Stopwatch.GetTimestamp();
        if (DataContext is PlayerViewModel player && player.UpdateSpectrum(elapsed))
            InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (DataContext is not PlayerViewModel { Spectrum: var spectrum })
            return;
        var bars = spectrum.Levels.Length;
        var blocks = (int)((ActualHeight + Gap) / (BlockHeight + Gap));
        var width = Math.Floor((ActualWidth + Gap) / bars) - Gap;
        for (var bar = 0; bar < bars; bar++)
        {
            var x = bar * (width + Gap);
            var lit = (int)Math.Round(spectrum.Levels[bar] * blocks);
            for (var block = 0; block < lit; block++)
                dc.DrawRectangle(GetBrush((double)block / blocks), null, GetBlock(x, block, width));
            var peak = (int)Math.Round(spectrum.Peaks[bar] * blocks) - 1;
            if (peak >= 0)
                dc.DrawRectangle(PeakBrush, null, GetBlock(x, peak, width));
        }
    }

    private Rect GetBlock(double x, int block, double width) =>
        new(x, ActualHeight - block * (BlockHeight + Gap) - BlockHeight, width, BlockHeight);

    private static readonly Brush[] Brushes = [MakeBrush(0x1F, 0xB8, 0x4F), MakeBrush(0x6B, 0xD8, 0x3A), MakeBrush(0xE8, 0xC8, 0x32), MakeBrush(0xE8, 0x4A, 0x32)];

    private static Brush GetBrush(double height) => Brushes[height < 0.4 ? 0 : height < 0.65 ? 1 : height < 0.85 ? 2 : 3];

    private static SolidColorBrush MakeBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
