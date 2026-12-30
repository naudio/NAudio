using System;
using System.Collections.Generic;
using System.Diagnostics;
using NAudio.Dsp;
using NAudio.Wave;

namespace NAudio.Effects;

/// <summary>
/// Collapses low frequencies to mono while leaving higher frequencies stereo — the
/// "bass mono" tool used to keep a mix's low end phase-coherent. Everything below
/// <see cref="Frequency"/> is summed to the centre; above it the stereo image is
/// untouched. Frequency changes glide so they do not click. Only stereo signals
/// are affected; other channel counts pass through unchanged.
/// </summary>
public sealed class MonoMakerEffect : AudioEffect, IParameterized
{
    private IReadOnlyList<EffectParameter>? parameters;

    /// <summary>Generic parameter list (excludes Bypass/Mix, which are on the base).</summary>
    public IReadOnlyList<EffectParameter> Parameters => parameters ??=
    [
        EffectParameter.Continuous("Frequency", "Hz", 20f, 1000f, () => Frequency, v => Frequency = v)
    ];

    private const float Q = 0.707f;
    private const int RetuneFrames = 16; // often enough to sound continuous

    private readonly ParameterSmoother octaves = new(); // the base 2 logarithm of the frequency
    private BiQuadFilter? sideLowPass;
    private int framesSinceRetune;
    private float frequency = 120f;

    /// <summary>
    /// Frequencies below this (Hz) are made mono. Default 120 Hz. Values below 1 Hz are
    /// clamped to 1 Hz.
    /// </summary>
    public float Frequency
    {
        get => frequency;
        set => frequency = value < 1f ? 1f : value;
    }

    /// <inheritdoc />
    protected override void OnConfigure(WaveFormat format)
    {
        var f = ClampToNyquist(frequency);
        octaves.Configure(format.SampleRate);
        octaves.Reset(MathF.Log2(f));
        sideLowPass = BiQuadFilter.LowPassFilter(format.SampleRate, f, Q);
    }

    /// <inheritdoc />
    protected override void ProcessBlock(Span<float> buffer)
    {
        Debug.Assert(sideLowPass is not null, "Configure must be called before ProcessBlock.");

        if (Channels != 2)
            return;

        octaves.SetTarget(MathF.Log2(ClampToNyquist(frequency)));
        for (var i = 0; i + 1 < buffer.Length; i += 2)
        {
            if (!octaves.IsSettled)
            {
                var octave = octaves.Process();
                if (++framesSinceRetune >= RetuneFrames || octaves.IsSettled)
                {
                    framesSinceRetune = 0;
                    sideLowPass.UpdateLowPassFilter(SampleRate, ClampToNyquist(MathF.Pow(2f, octave)), Q);
                }
            }

            var mid = (buffer[i] + buffer[i + 1]) * 0.5f;
            var side = (buffer[i] - buffer[i + 1]) * 0.5f;

            // Remove the low-frequency content of the side signal: that band
            // collapses to mono, higher frequencies keep their stereo width.
            var sideHigh = side - sideLowPass.Transform(side);

            buffer[i] = mid + sideHigh;
            buffer[i + 1] = mid - sideHigh;
        }
    }

    /// <inheritdoc />
    public override void Reset()
    {
        base.Reset();
        if (sideLowPass == null)
            return;
        var f = ClampToNyquist(frequency);
        octaves.Reset(MathF.Log2(f));
        sideLowPass.SetLowPassFilter(SampleRate, f, Q); // also clears its history
    }

    private float ClampToNyquist(float value)
    {
        var maximum = SampleRate * 0.5f - 1f;
        return value > maximum ? maximum : value;
    }
}
