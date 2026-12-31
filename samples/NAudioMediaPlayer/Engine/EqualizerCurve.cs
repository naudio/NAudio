using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// Finds what the bands do together, which isn't the same as the position of the sliders, as neighbouring bands overlap.
/// It measures a real equalizer rather than working it out from the filters.
/// </summary>
public static class EqualizerCurve
{
    public const double LowestHz = 20;
    public const double HighestHz = 20000;
    private const int Points = 200;
    private const int Size = 16384;

    /// <summary>Returns the level in decibels at frequencies that are evenly spaced by pitch.</summary>
    public static double[] Measure(IReadOnlyList<double> gains, int sampleRate)
    {
        var equalizer = new GraphicEqualizer();
        for (var i = 0; i < gains.Count; i++)
            equalizer.SetBandGain(i, (float)gains[i]);
        equalizer.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        // The spectrum of a click is the same at every frequency, so what comes out is the equalizer's own.
        var click = new float[Size];
        click[0] = 1;
        equalizer.Process(click);
        var spectrum = new Complex[Size / 2 + 1];
        new FftProcessor(Size).RealForward(click, spectrum);
        return [.. Enumerable.Range(0, Points).Select(i => GetLevel(spectrum, GetFrequency(i, Points) * Size / sampleRate))];
    }

    /// <summary>The frequency of one of the points.</summary>
    public static double GetFrequency(int index, int count) => LowestHz * Math.Pow(HighestHz / LowestHz, (double)index / (count - 1));

    private static double GetLevel(Complex[] spectrum, double bin)
    {
        var low = Math.Min((int)bin, spectrum.Length - 2);
        var part = Math.Min(1, bin - low);
        return GetLevel(spectrum[low]) * (1 - part) + GetLevel(spectrum[low + 1]) * part;
    }

    // The FFT divides by its size.
    private static double GetLevel(Complex value) =>
        10 * Math.Log10(((double)value.X * value.X + (double)value.Y * value.Y) * Size * Size + 1e-12);
}
