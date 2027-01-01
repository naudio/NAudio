using System;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioMediaPlayer.Engine;

/// <summary>NAudio's <see cref="GraphicEqualizer"/> with a preamp. Every change is smooth, including turning it off.</summary>
internal sealed class PlayerEqualizer : AudioEffect
{
    private readonly GraphicEqualizer bands = new();
    private readonly GainEffect preamp = new();

    public void Apply(EqualizerSettings settings)
    {
        Bypass = !settings.IsOn;
        preamp.GainDb = (float)settings.Preamp;
        for (var i = 0; i < bands.BandCount; i++)
            bands.SetBandGain(i, (float)settings.Gains[i]);
    }

    protected override void OnConfigure(WaveFormat format)
    {
        preamp.Configure(format);
        bands.Configure(format);
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        preamp.Process(buffer);
        bands.Process(buffer);
    }

    public override void Reset()
    {
        base.Reset();
        preamp.Reset();
        bands.Reset();
    }
}
