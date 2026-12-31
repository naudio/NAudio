using System;
using NAudio.Dsp;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// Turns audio into the bars of a spectrum analyzer. Bars jump up and slide down, and each has a peak that hangs for a
/// moment before it falls.
/// </summary>
public sealed class SpectrumMeter
{
    private const int Size = 2048;
    private const double LowestHz = 50;
    private const double HighestHz = 16000;
    private const double FloorDb = -66;
    private const double FallPerSecond = 1.8;
    private const double PeakHoldSeconds = 0.5;
    private const double PeakFallPerSecond = 0.9;

    /// <summary>Music gets quieter towards the treble, so without this only the left side would move.</summary>
    private const double TiltDbPerOctave = 3;

    private readonly FftProcessor fft = new(Size, FftWindowType.Hann);
    private readonly float[] stereo = new float[Size * 2];
    private readonly float[] mono = new float[Size];
    private readonly Complex[] spectrum = new Complex[Size / 2 + 1];
    private readonly double[] edges;
    private readonly double[] levels;
    private readonly double[] peaks;
    private readonly double[] held;

    public SpectrumMeter(int bars, int sampleRate)
    {
        levels = new double[bars];
        peaks = new double[bars];
        held = new double[bars];
        edges = new double[bars + 1];
        var highest = Math.Min(HighestHz, sampleRate / 2.0);
        for (var i = 0; i <= bars; i++)
            edges[i] = LowestHz * Math.Pow(highest / LowestHz, (double)i / bars) * Size / sampleRate;
    }

    /// <summary>The height of each bar, from 0 to 1.</summary>
    public ReadOnlySpan<double> Levels => levels;

    /// <summary>The height of each peak, from 0 to 1.</summary>
    public ReadOnlySpan<double> Peaks => peaks;

    /// <summary>Moves the bars on.</summary>
    /// <param name="player">Where the audio comes from, or null to let the bars fall.</param>
    /// <param name="latency">How long the output takes to play what it is given.</param>
    /// <param name="seconds">The time since the last update.</param>
    /// <returns>False if nothing moved.</returns>
    public bool Update(Player? player, TimeSpan latency, double seconds)
    {
        if (player != null)
            player.CopyRecent(stereo, latency);
        else
            Array.Clear(stereo);
        return Update(stereo, seconds);
    }

    internal bool Update(ReadOnlySpan<float> audio, double seconds)
    {
        for (var i = 0; i < Size; i++)
            mono[i] = (audio[i * 2] + audio[i * 2 + 1]) / 2;
        fft.RealForward(mono, spectrum);
        var hasMoved = false;
        for (var i = 0; i < levels.Length; i++)
        {
            var level = Math.Max(Measure(i), levels[i] - FallPerSecond * seconds);
            level = Math.Clamp(level, 0, 1);
            var peak = peaks[i];
            if (level >= peak)
            {
                peak = level;
                held[i] = PeakHoldSeconds;
            }
            else if (held[i] > 0)
            {
                held[i] -= seconds;
            }
            else
            {
                peak = Math.Max(level, peak - PeakFallPerSecond * seconds);
            }
            hasMoved |= level != levels[i] || peak != peaks[i];
            levels[i] = level;
            peaks[i] = peak;
        }
        return hasMoved;
    }

    private double Measure(int bar)
    {
        // The lowest bars are narrower than the FFT's bins, and share them.
        var first = (int)Math.Round(edges[bar]);
        var last = Math.Max(first, (int)Math.Round(edges[bar + 1]) - 1);
        double strongest = 0;
        for (var i = first; i <= Math.Min(last, Size / 2); i++)
            strongest = Math.Max(strongest, spectrum[i].X * (double)spectrum[i].X + spectrum[i].Y * (double)spectrum[i].Y);
        // The window and the split into positive and negative frequencies leave a quarter of a sine wave's level.
        var decibels = 10 * Math.Log10(strongest * 16 + 1e-20);
        var octaves = Math.Log2(Math.Max(1, edges[bar]) / edges[0]);
        return (decibels + (octaves - 4) * TiltDbPerOctave - FloorDb) / -FloorDb;
    }
}
