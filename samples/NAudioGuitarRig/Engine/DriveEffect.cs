using System;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// What drive pedals have in common: three knobs, and a clipping circuit that runs at a
/// higher sample rate, so that the harmonics it adds don't fold back as harsh tones.
/// </summary>
public abstract class DriveEffect : AudioEffect
{
    /// <summary>Volts at the guitar jack for a full-scale sample (about 12 dBu, a typical interface).</summary>
    protected const float VoltsAtFullScale = 4.4f;

    private readonly int oversampling;
    private readonly ParameterSmoother drive = new();
    private readonly ParameterSmoother tone = new();
    private readonly ParameterSmoother level = new();
    private Channel[] channels = [];
    private bool knobsChanged;

    /// <param name="oversampling">How many times faster the clipping runs: harder clipping needs more.</param>
    protected DriveEffect(int oversampling)
    {
        this.oversampling = oversampling;
    }

    /// <summary>Amount of overdrive, 0 to 1.</summary>
    public float Drive { get; set; } = 0.4f;

    /// <summary>Tone control, 0 to 1.</summary>
    public float Tone { get; set; } = 0.5f;

    /// <summary>Output volume, 0 to 1.</summary>
    public float Level { get; set; } = 0.6f;

    protected abstract Circuit CreateCircuit(float sampleRate, float highRate);

    protected override void OnConfigure(WaveFormat format)
    {
        foreach (var smoother in new[] { drive, tone, level })
            smoother.Configure(format.SampleRate);
        channels = new Channel[format.Channels];
        for (var i = 0; i < channels.Length; i++)
        {
            channels[i] = new Channel(new Oversampler(oversampling, format.SampleRate),
                CreateCircuit(format.SampleRate, (float)format.SampleRate * oversampling));
        }
        SnapKnobs();
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        drive.SetTarget(Drive);
        tone.SetTarget(Tone);
        level.SetTarget(Level);
        Span<float> work = stackalloc float[oversampling];

        for (var i = 0; i + channels.Length <= buffer.Length; i += channels.Length)
        {
            knobsChanged |= !drive.IsSettled || !tone.IsSettled || !level.IsSettled;
            var d = drive.Process();
            var t = tone.Process();
            var l = level.Process();
            for (var ch = 0; ch < channels.Length; ch++)
            {
                var (oversampler, circuit) = channels[ch];
                if (knobsChanged)
                    circuit.SetKnobs(d, t);
                oversampler.Upsample(buffer[i + ch] * VoltsAtFullScale, work);
                circuit.Clip(work);
                // Squared, for an audio-taper feel.
                buffer[i + ch] = circuit.Filter(oversampler.Downsample(work)) * l * l / VoltsAtFullScale;
            }
            knobsChanged = false;
        }
    }

    public override void Reset()
    {
        base.Reset();
        SnapKnobs();
        foreach (var (oversampler, circuit) in channels)
        {
            oversampler.Reset();
            circuit.Reset();
        }
    }

    /// <summary>The share of the distance a one-pole low-pass filter covers in each sample.</summary>
    protected static float OnePole(float cornerHz, float sampleRate) =>
        1f - MathF.Exp(-2f * MathF.PI * cornerHz / sampleRate);

    private void SnapKnobs()
    {
        drive.Reset(Drive);
        tone.Reset(Tone);
        level.Reset(Level);
        knobsChanged = true;
    }

    private sealed record Channel(Oversampler Oversampler, Circuit Circuit);

    /// <summary>One channel of a pedal's circuit. Signals are in volts.</summary>
    protected abstract class Circuit
    {
        public abstract void SetKnobs(float drive, float tone);

        /// <summary>The part that distorts, run on consecutive samples at the higher rate.</summary>
        public abstract void Clip(Span<float> volts);

        /// <summary>The tone control and make-up gain, at the normal rate.</summary>
        public abstract float Filter(float volts);

        public abstract void Reset();
    }
}

/// <summary>A pair of back-to-back diodes, which conduct sharply once the voltage across them is high enough.</summary>
/// <param name="SaturationCurrent">Leakage current in amps: higher for germanium, which clips sooner.</param>
/// <param name="Voltage">The ideality factor times the thermal voltage, which sets how gradual the knee is.</param>
public readonly record struct DiodePair(float SaturationCurrent, float Voltage)
{
    public static readonly DiodePair Silicon = new(2.52e-9f, 0.0453f);
    public static readonly DiodePair Germanium = new(2e-6f, 0.034f);

    /// <summary>
    /// Finds the voltage across the diodes, and a conductance beside them, that carries
    /// <paramref name="current"/>: conductance * v + 2 * Is * sinh(v / Vd) = current.
    /// </summary>
    public float Solve(float current, float conductance)
    {
        // The equation is odd, so solve for a positive current. Each term alone gives an
        // upper bound for v; starting from the smaller of them, Newton's method comes
        // down onto the answer without overshooting.
        var target = MathF.Abs(current);
        var v = MathF.Min(target / conductance, Voltage * MathF.Asinh(target / (2f * SaturationCurrent)));
        for (var n = 0; n < 5; n++)
        {
            var e = MathF.Exp(v / Voltage);
            var error = conductance * v + SaturationCurrent * (e - 1f / e) - target;
            var step = error / (conductance + SaturationCurrent / Voltage * (e + 1f / e));
            v -= step;
            if (MathF.Abs(step) < 1e-5f)
                break;
        }
        return MathF.CopySign(v, current);
    }
}
