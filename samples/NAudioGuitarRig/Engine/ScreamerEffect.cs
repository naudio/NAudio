using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A Tube Screamer style overdrive. The clipping stage is modelled from the circuit:
/// an op-amp whose feedback path holds a drive pot, a small capacitor and a pair of
/// back-to-back diodes. The input resistor and capacitor keep bass out of the clipping,
/// and the clean signal is added back underneath, which gives the pedal its mid focus
/// and touch response. The tone control is a simpler approximation.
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

        private readonly float inputCoefficient;
        private readonly float capacitorConductance;
        private readonly float darkCoefficient1;
        private readonly float darkCoefficient2;
        private readonly float brightCoefficient;
        private float conductance;
        private float brightness;
        private float inputCapacitor;
        private float clipper;
        private float dark1;
        private float dark2;
        private float bright;

        public Screamer(float sampleRate, float highRate)
        {
            inputCoefficient = OnePole(InputCornerHz, highRate);
            capacitorConductance = FeedbackCapacitor * highRate;
            darkCoefficient1 = OnePole(723f, sampleRate);
            darkCoefficient2 = OnePole(3200f, sampleRate);
            brightCoefficient = OnePole(5000f, sampleRate);
        }

        public override void SetKnobs(float drive, float tone)
        {
            conductance = capacitorConductance + 1f / (FeedbackResistor + DrivePot * drive * drive);
            brightness = tone;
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
            dark1 += darkCoefficient1 * (volts - dark1);
            dark2 += darkCoefficient2 * (dark1 - dark2);
            bright += brightCoefficient * (volts - bright);
            return 2f * (dark2 + brightness * (bright - dark2));
        }

        public override void Reset() => inputCapacitor = clipper = dark1 = dark2 = bright = 0f;
    }
}
