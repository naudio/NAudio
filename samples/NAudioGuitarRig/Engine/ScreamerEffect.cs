using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A Tube Screamer style overdrive. The clipping stage is modelled from the circuit:
/// an op-amp whose feedback path holds a drive pot, a small capacitor and a pair of
/// back-to-back diodes. The input resistor and capacitor keep bass out of the clipping,
/// and the clean signal is added back underneath, which gives the pedal its mid focus
/// and touch response. The tone control follows the circuit too, with a pot that changes
/// little until it is near either end, as on the original.
/// </summary>
public sealed class ScreamerEffect : DriveEffect
{
    public ScreamerEffect()
        : base(oversampling: 4)
    {
    }

    protected override Circuit CreateCircuit(float sampleRate, float highRate) => new Screamer(sampleRate, highRate);

    private sealed class Screamer : Circuit
    {
        private const float InputResistor = 4700f;
        private const float InputCornerHz = 720f;       // 4.7k and 47 nF
        private const float FeedbackResistor = 51e3f;
        private const float DrivePot = 500e3f;
        private const float FeedbackCapacitor = 51e-12f;

        // The tone control: a pot between the inputs of a second op-amp, with its wiper
        // going to ground through a small resistor and a capacitor.
        private const double ToneResistor = 1000;       // before the op-amp, and around it
        private const double TonePot = 20e3;
        private const double WiperResistor = 220;
        private const double ToneCapacitor = 0.22e-6;
        private const double BiasResistor = 10e3;

        private readonly float sampleRate;
        private readonly float inputCoefficient;
        private readonly float capacitorConductance;
        private float conductance;
        private float inputCapacitor;
        private float clipper;
        private float b0;
        private float b1;
        private float b2;
        private float a1;
        private float a2;
        private float tone1;
        private float tone2;

        public Screamer(float sampleRate, float highRate)
        {
            this.sampleRate = sampleRate;
            inputCoefficient = OnePole(InputCornerHz, highRate);
            capacitorConductance = FeedbackCapacitor * highRate;
        }

        public override void SetKnobs(float drive, float tone)
        {
            conductance = capacitorConductance + 1f / (FeedbackResistor + DrivePot * MathF.Pow(drive, 2.5f));

            var turn = 2.0 * tone - 1.0;
            var wiper = 0.5 + 0.5 * Math.Sign(turn) * Math.Pow(Math.Abs(turn), 1.6);
            var toInput = 1 / (TonePot * wiper + 1);
            var toFeedback = 1 / (TonePot * (1 - wiper) + 1);
            var both = toInput + toFeedback;
            var branch = ToneCapacitor * (1 + both * WiperResistor);
            const double loading = 1 + ToneResistor / BiasResistor;
            const double inputTime = ToneResistor * ToneCapacitor;

            // The circuit as (n0 + n1 s) / (d0 + d1 s + d2 s^2), then as a digital filter.
            var k = 2.0 * sampleRate;
            var n0 = both;
            var n1 = (branch + ToneResistor * toFeedback * ToneCapacitor) * k;
            var d0 = loading * both;
            var d1 = (loading * branch + inputTime * both + ToneResistor * toInput * ToneCapacitor) * k;
            var d2 = inputTime * branch * k * k;
            var scale = 1 / (d0 + d1 + d2);
            b0 = (float)((n0 + n1) * scale);
            b1 = (float)(2 * n0 * scale);
            b2 = (float)((n0 - n1) * scale);
            a1 = (float)(2 * (d0 - d2) * scale);
            a2 = (float)((d0 - d1 + d2) * scale);
        }

        public override void Clip(Span<float> volts)
        {
            foreach (ref var x in volts)
            {
                inputCapacitor += inputCoefficient * (x - inputCapacitor);
                var current = (x - inputCapacitor) / InputResistor;
                clipper = DiodePair.Silicon.Solve(current + capacitorConductance * clipper, conductance);
                x += clipper;
            }
        }

        public override float Filter(float volts)
        {
            var output = b0 * volts + tone1;
            tone1 = b1 * volts - a1 * output + tone2;
            tone2 = b2 * volts - a2 * output;
            return 2f * output;
        }

        public override void Reset() => inputCapacitor = clipper = tone1 = tone2 = 0f;
    }
}
