using System;
using System.Collections.Generic;
using System.Threading;

namespace NAudioDaw.Engine;

/// <summary>The peaks of a file that is still being recorded. One thread can add to it while another draws it.</summary>
internal sealed class GrowingPeaks(int channels)
{
    private const int StretchFrames = 512;

    private readonly Lock gate = new();
    private readonly List<Peak> peaks = [];
    private long samples;

    public long Frames
    {
        get
        {
            lock (gate)
                return samples / channels;
        }
    }

    public void Add(ReadOnlySpan<float> added)
    {
        lock (gate)
        {
            foreach (var sample in added)
            {
                if (samples++ % (StretchFrames * channels) == 0)
                    peaks.Add(new Peak(sample, sample));
                else
                    peaks[^1] = new Peak(Math.Min(peaks[^1].Low, sample), Math.Max(peaks[^1].High, sample));
            }
        }
    }

    public Peak Find(long from, long to)
    {
        lock (gate)
        {
            var last = (int)Math.Min(peaks.Count - 1, (to - 1) / StretchFrames);
            var (low, high) = (0f, 0f);
            for (var i = (int)Math.Max(0, from / StretchFrames); i <= last; i++)
                (low, high) = (Math.Min(low, peaks[i].Low), Math.Max(high, peaks[i].High));
            return new Peak(low, high);
        }
    }
}
