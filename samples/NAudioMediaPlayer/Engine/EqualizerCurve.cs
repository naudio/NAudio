using System;
using System.Collections.Generic;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// Finds what the bands do together, which isn't the same as the position of the sliders, as neighbouring bands overlap.
/// </summary>
public static class EqualizerCurve
{
    public const double LowestHz = 20;
    public const double HighestHz = 20000;
    private const int Points = 200;

    /// <summary>Returns the level in decibels at frequencies that are evenly spaced by pitch.</summary>
    public static double[] Measure(IReadOnlyList<double> gains, int sampleRate)
    {
        var equalizer = new GraphicEqualizer();
        for (var i = 0; i < gains.Count; i++)
            equalizer.SetBandGain(i, (float)gains[i]);
        equalizer.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        var frequencies = new float[Points];
        for (var i = 0; i < Points; i++)
            frequencies[i] = (float)Math.Min(GetFrequency(i, Points), sampleRate / 2.0);
        var levels = new float[Points];
        equalizer.GetResponse(frequencies, levels);
        return Array.ConvertAll(levels, l => (double)l);
    }

    /// <summary>The frequency of one of the points.</summary>
    public static double GetFrequency(int index, int count) => LowestHz * Math.Pow(HighestHz / LowestHz, (double)index / (count - 1));
}
