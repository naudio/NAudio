using System;
using System.Collections.Generic;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioWpfDemo.RealtimeEffectsDemo.CustomEffects;

/// <summary>
/// Cascadable high-pass + low-pass filter with selectable slope, built directly
/// from <see cref="BiQuadFilter"/> and <see cref="ParameterSmoother"/>.
/// Demonstrates how to compose a custom effect from the low-level filter
/// primitives, gliding the cutoffs so that moving them doesn't click. 12 dB/oct uses one biquad per side; 24
/// dB/oct cascades two biquads with Butterworth Q values.
/// </summary>
public sealed class FilterEffect : AudioEffect, IParameterized
{
    private const float ButterworthQ12 = 0.707106781f;
    private const float ButterworthQ24Stage1 = 0.541196100f;
    private const float ButterworthQ24Stage2 = 1.306562965f;
    private const int RetuneFrames = 16; // often enough to sound continuous

    private BiQuadFilter[,] hpf; // [channel, stage 0|1]
    private BiQuadFilter[,] lpf;
    // The base 2 logarithms of the cutoffs, so that they glide evenly in pitch.
    private readonly ParameterSmoother hpfOctaves = new();
    private readonly ParameterSmoother lpfOctaves = new();
    private int framesSinceRetune;
    private float hpfCutoffHz = 80f;
    private float lpfCutoffHz = 12000f;
    private bool hpfEnabled = true;
    private bool lpfEnabled = true;
    private int slopeIndex; // 0 = 12 dB/oct, 1 = 24 dB/oct

    private IReadOnlyList<EffectParameter> parameters;

    public IReadOnlyList<EffectParameter> Parameters => parameters ??= new[]
    {
        EffectParameter.Toggle("HPF On", () => hpfEnabled, v => hpfEnabled = v),
        EffectParameter.Continuous("HPF Cutoff", "Hz", 20f, 2000f,
            () => hpfCutoffHz, v => { hpfCutoffHz = v; hpfOctaves.SetTarget(MathF.Log2(v)); }),
        EffectParameter.Toggle("LPF On", () => lpfEnabled, v => lpfEnabled = v),
        EffectParameter.Continuous("LPF Cutoff", "Hz", 200f, 20000f,
            () => lpfCutoffHz, v => { lpfCutoffHz = v; lpfOctaves.SetTarget(MathF.Log2(v)); }),
        EffectParameter.Choice("Slope", new[] { "12 dB/oct", "24 dB/oct" },
            () => slopeIndex, i => { slopeIndex = i; Retune(); })
    };

    protected override void OnConfigure(WaveFormat format)
    {
        hpfOctaves.Configure(format.SampleRate);
        lpfOctaves.Configure(format.SampleRate);
        hpfOctaves.Reset(MathF.Log2(hpfCutoffHz));
        lpfOctaves.Reset(MathF.Log2(lpfCutoffHz));
        hpf = new BiQuadFilter[format.Channels, 2];
        lpf = new BiQuadFilter[format.Channels, 2];
        var (q1, q2) = SlopeQs();
        for (var ch = 0; ch < format.Channels; ch++)
        {
            hpf[ch, 0] = BiQuadFilter.HighPassFilter(format.SampleRate, hpfCutoffHz, q1);
            hpf[ch, 1] = BiQuadFilter.HighPassFilter(format.SampleRate, hpfCutoffHz, q2);
            lpf[ch, 0] = BiQuadFilter.LowPassFilter(format.SampleRate, lpfCutoffHz, q1);
            lpf[ch, 1] = BiQuadFilter.LowPassFilter(format.SampleRate, lpfCutoffHz, q2);
        }
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        if (hpf == null)
            return;
        var channels = Channels;
        var slope24 = slopeIndex == 1;
        var hp = hpfEnabled;
        var lp = lpfEnabled;
        for (var i = 0; i + channels <= buffer.Length; i += channels)
        {
            if (!hpfOctaves.IsSettled || !lpfOctaves.IsSettled)
            {
                hpfOctaves.Process();
                lpfOctaves.Process();
                if (++framesSinceRetune >= RetuneFrames || (hpfOctaves.IsSettled && lpfOctaves.IsSettled))
                    Retune();
            }
            for (var ch = 0; ch < channels; ch++)
            {
                var s = buffer[i + ch];
                if (hp)
                {
                    s = hpf[ch, 0].Transform(s);
                    if (slope24) s = hpf[ch, 1].Transform(s);
                }
                if (lp)
                {
                    s = lpf[ch, 0].Transform(s);
                    if (slope24) s = lpf[ch, 1].Transform(s);
                }
                buffer[i + ch] = s;
            }
        }
    }

    public override void Reset()
    {
        base.Reset();
        if (hpf == null)
            return;
        for (var ch = 0; ch < Channels; ch++)
        {
            hpf[ch, 0].ResetState(); hpf[ch, 1].ResetState();
            lpf[ch, 0].ResetState(); lpf[ch, 1].ResetState();
        }
        hpfOctaves.Reset(MathF.Log2(hpfCutoffHz));
        lpfOctaves.Reset(MathF.Log2(lpfCutoffHz));
        Retune();
    }

    private (float Stage1, float Stage2) SlopeQs() => slopeIndex == 1
        ? (ButterworthQ24Stage1, ButterworthQ24Stage2)
        : (ButterworthQ12, ButterworthQ12); // stage 2 is unused for 12 dB/oct

    /// <summary>
    /// Moves the filters to where the cutoffs have got to. The Update methods keep a filter's
    /// history, so a small step doesn't click, where the Set methods would clear it.
    /// </summary>
    private void Retune()
    {
        framesSinceRetune = 0;
        if (hpf == null)
            return;
        var (q1, q2) = SlopeQs();
        var hpfHz = MathF.Pow(2f, hpfOctaves.Current);
        var lpfHz = MathF.Pow(2f, lpfOctaves.Current);
        for (var ch = 0; ch < Channels; ch++)
        {
            hpf[ch, 0].UpdateHighPassFilter(SampleRate, hpfHz, q1);
            hpf[ch, 1].UpdateHighPassFilter(SampleRate, hpfHz, q2);
            lpf[ch, 0].UpdateLowPassFilter(SampleRate, lpfHz, q1);
            lpf[ch, 1].UpdateLowPassFilter(SampleRate, lpfHz, q2);
        }
    }
}
