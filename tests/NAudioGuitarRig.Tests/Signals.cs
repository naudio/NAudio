using System;

namespace NAudioGuitarRig.Tests;

internal static class Signals
{
    public const int SampleRate = 48000;

    public static float[] Sine(double frequency, double amplitude, int samples)
    {
        var result = new float[samples];
        for (var i = 0; i < samples; i++)
            result[i] = (float)(amplitude * Math.Sin(2 * Math.PI * frequency * i / SampleRate));
        return result;
    }

    /// <summary>
    /// Amplitude of one frequency over the last second, so whole-number frequencies
    /// don't leak into each other.
    /// </summary>
    public static double Amplitude(ReadOnlySpan<float> signal, double frequency)
    {
        var tail = signal[^SampleRate..];
        double re = 0, im = 0;
        for (var i = 0; i < tail.Length; i++)
        {
            var phase = 2 * Math.PI * frequency * i / SampleRate;
            re += tail[i] * Math.Cos(phase);
            im += tail[i] * Math.Sin(phase);
        }
        return 2 * Math.Sqrt(re * re + im * im) / tail.Length;
    }

    public static double Rms(ReadOnlySpan<float> signal)
    {
        double sum = 0;
        foreach (var x in signal)
            sum += (double)x * x;
        return Math.Sqrt(sum / signal.Length);
    }

    public static double Decibels(double ratio) => 20 * Math.Log10(Math.Max(ratio, 1e-12));
}
