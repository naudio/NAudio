using System;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A Tube Screamer style overdrive. The clipping stage is modelled from the circuit:
/// an op-amp whose feedback path holds a drive pot, a small capacitor and a pair of
/// back-to-back diodes. The input resistor and capacitor keep bass out of the clipping,
/// and the clean signal is added back underneath, which gives the pedal its mid focus
/// and touch response. The tone control is a simpler approximation.
/// </summary>
public sealed class ScreamerEffect : AudioEffect
{
    /// <summary>Volts at the guitar jack for a full-scale sample (about 12 dBu, a typical interface).</summary>
    private const float VoltsAtFullScale = 4.4f;

    private const float InputResistor = 4700f;
    private const float InputCornerHz = 720f;       // 4.7k and 47 nF
    private const float FeedbackResistor = 51e3f;
    private const float DrivePot = 500e3f;
    private const float FeedbackCapacitor = 51e-12f;
    private const float DiodeSaturationCurrent = 2.52e-9f;
    private const float DiodeVoltage = 0.0453f;     // ideality factor x thermal voltage
    private const int OversampleFactor = 4;

    private readonly ParameterSmoother drive = new();
    private readonly ParameterSmoother tone = new();
    private readonly ParameterSmoother level = new();
    private Channel[] channels = [];
    private float inputCoefficient;
    private float capacitorConductance;
    private float darkCoefficient1;
    private float darkCoefficient2;
    private float brightCoefficient;

    /// <summary>Amount of overdrive, 0 to 1.</summary>
    public float Drive { get; set; } = 0.4f;

    /// <summary>Tone, 0 (dark) to 1 (bright).</summary>
    public float Tone { get; set; } = 0.5f;

    /// <summary>Output volume, 0 to 1.</summary>
    public float Level { get; set; } = 0.6f;

    protected override void OnConfigure(WaveFormat format)
    {
        var highRate = (float)format.SampleRate * OversampleFactor;
        inputCoefficient = OnePole(InputCornerHz, highRate);
        capacitorConductance = FeedbackCapacitor * highRate;
        darkCoefficient1 = OnePole(723f, format.SampleRate);
        darkCoefficient2 = OnePole(3200f, format.SampleRate);
        brightCoefficient = OnePole(5000f, format.SampleRate);
        foreach (var smoother in new[] { drive, tone, level })
            smoother.Configure(format.SampleRate);
        SnapSmoothers();

        channels = new Channel[format.Channels];
        for (var i = 0; i < channels.Length; i++)
            channels[i] = new Channel(new Oversampler(OversampleFactor, format.SampleRate));
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        drive.SetTarget(Drive);
        tone.SetTarget(Tone);
        level.SetTarget(Level);
        Span<float> work = stackalloc float[OversampleFactor];

        for (var i = 0; i + channels.Length <= buffer.Length; i += channels.Length)
        {
            var d = drive.Process();
            var t = tone.Process();
            var l = level.Process();
            // Squared, for an audio-taper feel.
            var conductance = capacitorConductance + 1f / (FeedbackResistor + DrivePot * d * d);
            var gain = 2f * l * l / VoltsAtFullScale;

            for (var ch = 0; ch < channels.Length; ch++)
            {
                var c = channels[ch];
                c.Oversampler.Upsample(buffer[i + ch] * VoltsAtFullScale, work);
                for (var k = 0; k < work.Length; k++)
                {
                    var x = work[k];
                    c.InputCapacitor += inputCoefficient * (x - c.InputCapacitor);
                    var current = (x - c.InputCapacitor) / InputResistor;
                    c.Clipper = SolveClipper(current + capacitorConductance * c.Clipper, conductance);
                    work[k] = x + c.Clipper;
                }
                var clipped = c.Oversampler.Downsample(work);

                c.Dark1 += darkCoefficient1 * (clipped - c.Dark1);
                c.Dark2 += darkCoefficient2 * (c.Dark1 - c.Dark2);
                c.Bright += brightCoefficient * (clipped - c.Bright);
                buffer[i + ch] = (c.Dark2 + t * (c.Bright - c.Dark2)) * gain;
            }
        }
    }

    public override void Reset()
    {
        base.Reset();
        SnapSmoothers();
        foreach (var channel in channels)
            channel.Reset();
    }

    /// <summary>
    /// Finds the voltage across the feedback network that carries <paramref name="current"/>:
    /// conductance * v + 2 * Is * sinh(v / Vd) = current.
    /// </summary>
    internal static float SolveClipper(float current, float conductance)
    {
        // The equation is odd, so solve for a positive current. Each term alone gives an
        // upper bound for v; starting from the smaller of them, Newton's method comes
        // down onto the answer without overshooting.
        var target = MathF.Abs(current);
        var v = MathF.Min(target / conductance,
            DiodeVoltage * MathF.Asinh(target / (2f * DiodeSaturationCurrent)));
        for (var n = 0; n < 5; n++)
        {
            var e = MathF.Exp(v / DiodeVoltage);
            var error = conductance * v + DiodeSaturationCurrent * (e - 1f / e) - target;
            var step = error / (conductance + DiodeSaturationCurrent / DiodeVoltage * (e + 1f / e));
            v -= step;
            if (MathF.Abs(step) < 1e-5f)
                break;
        }
        return MathF.CopySign(v, current);
    }

    private void SnapSmoothers()
    {
        drive.Reset(Drive);
        tone.Reset(Tone);
        level.Reset(Level);
    }

    private static float OnePole(float cornerHz, float sampleRate) =>
        1f - MathF.Exp(-2f * MathF.PI * cornerHz / sampleRate);

    private sealed class Channel
    {
        public Channel(Oversampler oversampler)
        {
            Oversampler = oversampler;
        }

        public Oversampler Oversampler { get; }
        public float InputCapacitor;
        public float Clipper;
        public float Dark1;
        public float Dark2;
        public float Bright;

        public void Reset()
        {
            Oversampler.Reset();
            InputCapacitor = Clipper = Dark1 = Dark2 = Bright = 0f;
        }
    }
}
