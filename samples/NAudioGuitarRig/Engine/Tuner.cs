using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

namespace NAudioGuitarRig.Engine;

/// <summary>The nearest note to what is being played, and how far off it is.</summary>
public readonly record struct TunerReading(string Note, int Octave, double Cents, double Frequency);

/// <summary>
/// A guitar tuner. The audio thread only copies samples in; the control thread does the
/// work when it asks for a reading, so tuning adds next to nothing to the audio load.
/// </summary>
/// <remarks>
/// Finds the pitch with the normalised square difference function from "A Smarter Way to
/// Find Pitch" (McLeod and Wyvill, 2005): how well the signal matches itself after a
/// delay, from 1 for a perfect match to -1. The first strong peak is one cycle.
/// </remarks>
public sealed class Tuner
{
    private const int Window = 4096;
    private const double LowestFrequency = 28;
    private const double HighestFrequency = 1400;
    private const double QuietestRms = 0.002;
    private const double LeastClarity = 0.85;
    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    // Several times longer than a reading needs, so the audio thread can't catch up with
    // the part being copied.
    private readonly float[] ring = new float[32768];
    private readonly double[] recent = new double[5];
    private readonly double[] sorted = new double[5];
    private float[] samples = [];
    private float[] match = [];
    private double rate;
    private int step = 1;
    private int stepCount;
    private float stepSum;
    private long written;
    private int recentCount;
    private volatile bool isOn = true;

    /// <summary>When off, it neither listens nor does any work.</summary>
    public bool IsOn
    {
        get => isOn;
        set => isOn = value;
    }

    /// <summary>Starts listening. Only call while no audio is running.</summary>
    public void Begin(int sampleRate)
    {
        End();
        step = Math.Max(1, (int)Math.Round(sampleRate / 48000.0));
        rate = (double)sampleRate / step;
        match = new float[(int)(rate / LowestFrequency) + 2];
        samples = new float[Window + match.Length];
    }

    /// <summary>Forgets everything heard. Only call while no audio is running.</summary>
    public void End()
    {
        written = 0;
        stepCount = 0;
        stepSum = 0f;
        recentCount = 0;
    }

    /// <summary>Takes in a block on the audio thread. High sample rates are averaged down to about 48 kHz.</summary>
    public void Listen(ReadOnlySpan<float> guitar)
    {
        if (!isOn)
            return;
        var position = written;
        foreach (var sample in guitar)
        {
            stepSum += sample;
            if (++stepCount < step)
                continue;
            ring[position++ & (ring.Length - 1)] = stepSum / step;
            stepSum = 0f;
            stepCount = 0;
        }
        Volatile.Write(ref written, position);
    }

    /// <summary>The note being played now, or null if there isn't a clear one.</summary>
    public TunerReading? Read()
    {
        var frequency = isOn ? FindFrequency() : null;
        if (frequency == null)
        {
            recentCount = 0;
            return null;
        }

        // The median of the last few steadies the needle and drops any stray reading. A
        // new note starts again, so it shows at once.
        if (recentCount > 0 && Math.Abs(Math.Log2(frequency.Value / recent[(recentCount - 1) % recent.Length])) > 1 / 24.0)
            recentCount = 0;
        recent[recentCount++ % recent.Length] = frequency.Value;
        var count = Math.Min(recentCount, recent.Length);
        recent.AsSpan(0, count).CopyTo(sorted);
        Array.Sort(sorted, 0, count);
        return Describe(sorted[count / 2]);
    }

    private static TunerReading Describe(double frequency)
    {
        var pitch = 69 + 12 * Math.Log2(frequency / 440);
        var note = (int)Math.Round(pitch);
        return new TunerReading(NoteNames[note % 12], note / 12 - 1, 100 * (pitch - note), frequency);
    }

    private double? FindFrequency()
    {
        var end = Volatile.Read(ref written);
        if (samples.Length == 0 || end < samples.Length)
            return null;
        double sum = 0;
        for (var i = 0; i < samples.Length; i++)
            sum += samples[i] = ring[(end - samples.Length + i) & (ring.Length - 1)];
        var mean = (float)(sum / samples.Length);
        double first = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] -= mean;
            if (i < Window)
                first += samples[i] * samples[i];
        }
        // Written this way round so that invalid samples count as silence too.
        if (!(Math.Sqrt(first / Window) >= QuietestRms))
            return null;

        var start = samples.AsSpan(0, Window);
        var delayed = first;
        var best = 0f;
        var pastFirstDip = false;
        match[0] = 1f;
        for (var lag = 1; lag < match.Length; lag++)
        {
            delayed += samples[lag + Window - 1] * samples[lag + Window - 1] - samples[lag - 1] * samples[lag - 1];
            match[lag] = (float)(2 * Dot(start, samples.AsSpan(lag, Window)) / (first + delayed));
            pastFirstDip |= match[lag] < 0;
            if (pastFirstDip)
                best = Math.Max(best, match[lag]);
        }
        if (best < LeastClarity)
            return null;

        var from = 1;
        while (match[from] >= 0)
            from++;
        for (var lag = from; lag < match.Length - 1; lag++)
        {
            if (match[lag] < 0.93f * best || match[lag] < match[lag - 1] || match[lag] < match[lag + 1])
                continue;
            // Fit a parabola through the top three points to place the peak between samples.
            double left = match[lag - 1], top = match[lag], right = match[lag + 1];
            var bend = left - 2 * top + right;
            var frequency = rate / (lag + (bend < 0 ? 0.5 * (left - right) / bend : 0));
            return frequency <= HighestFrequency ? frequency : null;
        }
        return null;
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var va = MemoryMarshal.Cast<float, Vector<float>>(a);
        var vb = MemoryMarshal.Cast<float, Vector<float>>(b);
        var sum = Vector<float>.Zero;
        for (var i = 0; i < va.Length; i++)
            sum += va[i] * vb[i];
        return Vector.Sum(sum); // Window is a multiple of every vector size
    }
}
