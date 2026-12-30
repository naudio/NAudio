using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A seven-band graphic equaliser for guitar, in the style of a BOSS GE-7. It is NAudio's
/// <see cref="Equalizer"/> with a level control, and the headroom of a pedal.
/// </summary>
public sealed class GraphicEqEffect : AudioEffect
{
    private const float Q = 1.2f;

    private readonly Equalizer equalizer = new([.. Frequencies.Select(hz => EqualizerBand.Peaking(hz, Q, 0f))]);
    private readonly GainEffect level = new();
    private float levelDb;

    /// <summary>The centre of each band in Hz.</summary>
    public static IReadOnlyList<float> Frequencies { get; } = [100f, 200f, 400f, 800f, 1600f, 3200f, 6400f];

    public float LevelDb
    {
        get => levelDb;
        set => level.GainDb = levelDb = value;
    }

    public void SetGain(int band, float decibels)
    {
        equalizer.Bands[band].GainDb = decibels;
        equalizer.Update();
    }

    protected override void OnConfigure(WaveFormat format)
    {
        equalizer.Configure(format);
        level.Configure(format);
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        equalizer.Process(buffer);
        level.Process(buffer);
        foreach (ref var sample in buffer)
            sample = Limit(sample);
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
        equalizer.Reset();
        level.Reset();
    }
}
