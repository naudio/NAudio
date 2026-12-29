using System;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioSamples.Shared;

/// <summary>
/// Bass, middle and treble controls. Unlike the library's <see cref="Equalizer"/>, a gain can be
/// moved in small steps while it plays without allocating.
/// </summary>
public sealed class ThreeBandEqEffect : AudioEffect
{
    /// <summary>The most that each control adds or takes away.</summary>
    public const float RangeDb = 12f;

    private const int Bands = 3;

    private readonly float bassHz;
    private readonly float middleHz;
    private readonly float middleQ;
    private readonly float trebleHz;
    private readonly float[] gainsDb = new float[Bands];
    private readonly ToneFilter[] filters = new ToneFilter[Bands];
    private (float First, float Second)[] states = [];

    public ThreeBandEqEffect(float bassHz, float middleHz, float middleQ, float trebleHz)
    {
        this.bassHz = bassHz;
        this.middleHz = middleHz;
        this.middleQ = middleQ;
        this.trebleHz = trebleHz;
    }

    /// <summary>Moves a control: 0 is bass, 1 is middle and 2 is treble.</summary>
    public void SetGain(int band, float decibels)
    {
        gainsDb[band] = decibels;
        if (WaveFormat != null)
            filters[band] = Design(band);
    }

    protected override void OnConfigure(WaveFormat format)
    {
        states = new (float, float)[Bands * format.Channels];
        for (var i = 0; i < Bands; i++)
            filters[i] = Design(i);
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        for (var ch = 0; ch < Channels; ch++)
        {
            for (var band = 0; band < Bands; band++)
                filters[band].Process(buffer, ch, Channels, ref states[ch * Bands + band]);
        }
    }

    public override void Reset()
    {
        base.Reset();
        Array.Clear(states);
    }

    private ToneFilter Design(int band) => band switch
    {
        0 => ToneFilter.LowShelf(bassHz, gainsDb[band], SampleRate),
        1 => ToneFilter.Peak(middleHz, middleQ, gainsDb[band], SampleRate),
        _ => ToneFilter.HighShelf(trebleHz, gainsDb[band], SampleRate),
    };
}
