using System;
using System.Collections.Generic;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A seven-band graphic equaliser for guitar, in the style of a BOSS GE-7. NAudio's own
/// <see cref="GraphicEqualizer"/> makes new filters for each change, which suits playback.
/// These filters can be moved smoothly while playing without allocating.
/// </summary>
/// <remarks>The filters are Andrew Simper's state variable form of a peaking filter.</remarks>
public sealed class GraphicEqEffect : AudioEffect
{
    private const float Q = 1.2f;

    private readonly float[] gainsDb = new float[Frequencies.Count];
    private readonly Band[] bands = new Band[Frequencies.Count];
    private (float First, float Second)[] states = [];
    private float level = 1f;

    /// <summary>The centre of each band in Hz.</summary>
    public static IReadOnlyList<float> Frequencies { get; } = [100f, 200f, 400f, 800f, 1600f, 3200f, 6400f];

    public void SetGain(int band, float decibels)
    {
        gainsDb[band] = decibels;
        if (WaveFormat != null)
            bands[band] = Design(band);
    }

    public void SetLevel(float decibels) => level = MathF.Pow(10f, decibels / 20f);

    protected override void OnConfigure(WaveFormat format)
    {
        states = new (float, float)[Frequencies.Count * format.Channels];
        for (var i = 0; i < bands.Length; i++)
            bands[i] = Design(i);
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        var channels = Channels;
        for (var ch = 0; ch < channels; ch++)
        {
            for (var b = 0; b < bands.Length; b++)
            {
                var band = bands[b];
                var (first, second) = states[ch * bands.Length + b];
                for (var i = ch; i < buffer.Length; i += channels)
                {
                    var x = buffer[i];
                    var v3 = x - second;
                    var v1 = band.A1 * first + band.A2 * v3;
                    var v2 = second + band.A2 * first + band.A3 * v3;
                    first = 2f * v1 - first;
                    second = 2f * v2 - second;
                    buffer[i] = x + band.Peak * v1;
                }
                states[ch * bands.Length + b] = (first, second);
            }
        }
        foreach (ref var sample in buffer)
            sample = Limit(sample * level);
    }

    /// <summary>
    /// Every slider at the top adds over 30 dB. A real pedal runs out of battery voltage
    /// long before that, so peaks above full scale are rounded off and never reach twice it.
    /// </summary>
    private static float Limit(float x)
    {
        var size = MathF.Abs(x);
        return size <= 1f ? x : MathF.CopySign(1f + MathF.Tanh(size - 1f), x);
    }

    public override void Reset()
    {
        base.Reset();
        Array.Clear(states);
    }

    private Band Design(int band)
    {
        var amplitude = MathF.Pow(10f, gainsDb[band] / 40f);
        var g = MathF.Tan(MathF.PI * MathF.Min(Frequencies[band], SampleRate * 0.45f) / SampleRate);
        var k = 1f / (Q * amplitude);
        var a1 = 1f / (1f + g * (g + k));
        return new Band(a1, g * a1, g * g * a1, k * (amplitude * amplitude - 1f));
    }

    private readonly record struct Band(float A1, float A2, float A3, float Peak);
}
