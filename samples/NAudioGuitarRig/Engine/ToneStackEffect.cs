using System;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// The amp's bass, middle and treble. A capture is of an amp at one setting, so these don't
/// copy the circuit of any particular amp: they shape what comes out of the capture, and do
/// nothing in the middle of their range.
/// </summary>
public sealed class ToneStackEffect : AudioEffect
{
    /// <summary>The most that each control adds or takes away.</summary>
    public const float RangeDb = 12f;

    private const int Bands = 3;

    private readonly float[] gainsDb = new float[Bands];
    private readonly ToneFilter[] filters = new ToneFilter[Bands];
    private (float First, float Second)[] states = [];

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
        0 => ToneFilter.LowShelf(150f, gainsDb[band], SampleRate),
        1 => ToneFilter.Peak(550f, 0.6f, gainsDb[band], SampleRate),
        _ => ToneFilter.HighShelf(2200f, gainsDb[band], SampleRate),
    };
}
