using System;
using System.Collections.Generic;
using System.Diagnostics;
using NAudio.Dsp;
using NAudio.Wave;

namespace NAudio.Effects;

/// <summary>
/// Chorus: a short LFO-modulated delay mixed with the dry signal to thicken and
/// detune it. Classic single-LFO design applied to every channel, optionally with
/// the sweep offset between left and right (<see cref="StereoPhase"/>).
/// </summary>
public sealed class ChorusEffect : AudioEffect, IParameterized
{
    private IReadOnlyList<EffectParameter>? parameters;

    /// <summary>Generic parameter list (excludes Bypass/Mix, which are on the base).</summary>
    public IReadOnlyList<EffectParameter> Parameters => parameters ??=
    [
        EffectParameter.Continuous("Base Delay", "ms", 1f, 50f, () => BaseDelayMs, v => BaseDelayMs = v),
        EffectParameter.Continuous("Depth", "ms", 0f, 30f, () => DepthMs, v => DepthMs = v),
        EffectParameter.Continuous("Rate", "Hz", 0.05f, 10f, () => RateHz, v => RateHz = v),
        EffectParameter.Continuous("Feedback", "", 0f, 0.95f, () => Feedback, v => Feedback = v),
        EffectParameter.Continuous("Stereo Phase", "°", 0f, 180f, () => StereoPhase, v => StereoPhase = v)
    ];

    private Lfo? lfo;
    private DelayLine[] lines = Array.Empty<DelayLine>();

    /// <summary>Centre delay in milliseconds. Default 15 ms.</summary>
    public float BaseDelayMs { get; set; } = 15f;

    /// <summary>Modulation depth in milliseconds. Default 8 ms.</summary>
    public float DepthMs { get; set; } = 8f;

    /// <summary>Modulation rate in Hz. Default 0.8 Hz.</summary>
    public float RateHz { get; set; } = 0.8f;

    /// <summary>Feedback amount, 0 to &lt; 1. Default 0.</summary>
    public float Feedback { get; set; }

    /// <summary>
    /// How far the sweep of the right channel runs ahead of the left, in degrees.
    /// 180 makes them move in opposite directions, for the widest sound. Default 0,
    /// which treats every channel the same. No effect on mono.
    /// </summary>
    public float StereoPhase { get; set; }

    /// <summary>
    /// Creates a chorus with a 50/50 default mix.
    /// </summary>
    public ChorusEffect()
    {
        Mix = 0.5f;
    }

    /// <summary>
    /// Locks <see cref="RateHz"/> to a tempo and note division.
    /// </summary>
    public void SyncToTempo(double bpm, NoteDivision division)
        => RateHz = (float)TempoTime.Hertz(bpm, division);

    /// <inheritdoc />
    protected override void OnConfigure(WaveFormat format)
    {
        lfo = new Lfo(format.SampleRate);
        var max = (int)((BaseDelayMs + DepthMs + 5f) * 0.001f * format.SampleRate) + 2;
        lines = new DelayLine[format.Channels];
        for (var ch = 0; ch < format.Channels; ch++)
            lines[ch] = new DelayLine(max);
    }

    /// <inheritdoc />
    protected override void ProcessBlock(Span<float> buffer)
    {
        Debug.Assert(lfo is not null, "Configure must be called before ProcessBlock.");

        var channels = Channels;
        lfo.FrequencyHz = RateHz <= 0f ? 0.01f : RateHz;
        var feedback = Math.Clamp(Feedback, 0f, 0.99f);
        var baseSamples = BaseDelayMs * 0.001f * SampleRate;
        var depthSamples = DepthMs * 0.001f * SampleRate;
        var maxSamples = lines[0].MaxDelaySamples;
        var phaseOffset = StereoPhase / 360f;

        for (var i = 0; i + channels <= buffer.Length; i += channels)
        {
            var rightLfo = phaseOffset == 0f ? 0f : lfo.Peek(phaseOffset);
            var left = DelayFor(lfo.Process());
            var right = phaseOffset == 0f ? left : DelayFor(rightLfo);

            for (var ch = 0; ch < channels; ch++)
            {
                var delayed = lines[ch].Read((ch & 1) == 0 ? left : right);
                lines[ch].Write(buffer[i + ch] + delayed * feedback);
                buffer[i + ch] = delayed;
            }
        }

        float DelayFor(float lfoValue)
        {
            var mod = 0.5f * (1f + lfoValue);
            var d = baseSamples + depthSamples * mod;
            if (d < 1f) d = 1f;
            else if (d > maxSamples - 1) d = maxSamples - 1;
            return d;
        }
    }

    /// <inheritdoc />
    public override void Reset()
    {
        base.Reset();
        lfo?.Reset();
        foreach (var line in lines)
            line.Reset();
    }
}
