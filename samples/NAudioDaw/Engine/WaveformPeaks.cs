using System;
using System.Collections.Generic;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>
/// The lowest and highest samples in each short stretch of a file, for drawing it. There are
/// several sizes of stretch, so that a long file is as quick to draw as a short one.
/// </summary>
public sealed class WaveformPeaks
{
    public const int FinestFrames = 64;
    private const int Factor = 8;

    private readonly List<Peak[]> levels = [];

    private WaveformPeaks(List<Peak> finest)
    {
        levels.Add([.. finest]);
        while (levels[^1].Length > Factor)
        {
            var fine = levels[^1];
            var coarse = new Peak[(fine.Length + Factor - 1) / Factor];
            for (var i = 0; i < coarse.Length; i++)
                coarse[i] = Combine(fine.AsSpan(i * Factor, Math.Min(Factor, fine.Length - i * Factor)));
            levels.Add(coarse);
        }
    }

    /// <summary>Reads a whole WAV file. Stereo channels are combined.</summary>
    public static WaveformPeaks Read(string path, CancellationToken cancellation = default)
    {
        using var reader = new WaveFileReader(path);
        var samples = reader.ToSampleProvider();
        var stretch = FinestFrames * reader.WaveFormat.Channels;
        var buffer = new float[stretch * 256];
        var peaks = new List<Peak>();
        int filled;
        do
        {
            cancellation.ThrowIfCancellationRequested();
            filled = 0;
            int read;
            while (filled < buffer.Length && (read = samples.Read(buffer.AsSpan(filled))) > 0)
                filled += read;
            for (var i = 0; i < filled; i += stretch)
            {
                var (low, high) = (float.MaxValue, float.MinValue);
                foreach (var sample in buffer.AsSpan(i, Math.Min(stretch, filled - i)))
                    (low, high) = (Math.Min(low, sample), Math.Max(high, sample));
                peaks.Add(new Peak(low, high));
            }
        }
        while (filled == buffer.Length);
        return new WaveformPeaks(peaks);
    }

    /// <summary>The lowest and highest samples between two frames. It can include a few on either side.</summary>
    public Peak Find(long from, long to)
    {
        var (level, size) = (0, (long)FinestFrames);
        while (level + 1 < levels.Count && size * Factor <= to - from)
            (level, size) = (level + 1, size * Factor);
        var peaks = levels[level];
        var first = Math.Max(0, from / size);
        var last = Math.Min(peaks.Length, (to + size - 1) / size);
        return first < last ? Combine(peaks.AsSpan((int)first, (int)(last - first))) : default;
    }

    private static Peak Combine(ReadOnlySpan<Peak> peaks)
    {
        var (low, high) = peaks[0];
        foreach (var peak in peaks)
            (low, high) = (Math.Min(low, peak.Low), Math.Max(high, peak.High));
        return new Peak(low, high);
    }
}

public readonly record struct Peak(float Low, float High);
