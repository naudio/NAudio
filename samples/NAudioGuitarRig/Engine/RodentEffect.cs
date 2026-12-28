using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A RAT style distortion. An op-amp with enormous gain feeds a pair of diodes to ground,
/// which clip hard. The op-amp is a slow one: at high gain it can't keep up with treble
/// or steep edges, and that is a good part of the pedal's thick, slightly ragged sound.
/// </summary>
public sealed class RodentEffect : DriveEffect
{
    public RodentEffect()
        : base(oversampling: 8)
    {
    }

    protected override Circuit CreateCircuit(float sampleRate, float highRate) => new Rodent(sampleRate, highRate);

    private sealed class Rodent : Circuit
    {
        // Two resistor and capacitor pairs set the gain. The second adds more above 1.5 kHz.
        private const float LowResistor = 560f;
        private const float LowCornerHz = 60f;          // 560 ohms and 4.7 uF
        private const float HighResistor = 47f;
        private const float HighCornerHz = 1540f;       // 47 ohms and 2.2 uF
        private const float DistortionPot = 100e3f;
        private const float LowestFeedback = 700f;      // some distortion is left with the knob right down
        private const float FeedbackCapacitor = 100e-12f;
        private const float GainBandwidthHz = 1e6f;     // LM308
        private const float SlewVoltsPerSecond = 0.3e6f;
        private const float SupplyVolts = 4.2f;
        private const float DiodeResistor = 1000f;
        private const float FilterCapacitor = 3.3e-9f;

        private readonly float sampleRate;
        private readonly float highRate;
        private readonly float lowCoefficient;
        private readonly float highCoefficient;
        private readonly float largestStep;
        private float feedback;
        private float opAmpCoefficient;
        private float filterCoefficient;
        private float lowCapacitor;
        private float highCapacitor;
        private float opAmp;
        private float filtered;

        public Rodent(float sampleRate, float highRate)
        {
            this.sampleRate = sampleRate;
            this.highRate = highRate;
            lowCoefficient = OnePole(LowCornerHz, highRate);
            highCoefficient = OnePole(HighCornerHz, highRate);
            largestStep = SlewVoltsPerSecond / highRate;
        }

        public override void SetKnobs(float drive, float tone)
        {
            feedback = LowestFeedback + DistortionPot * MathF.Pow(drive, 2.7f);
            var gain = 1f + feedback / LowResistor + feedback / HighResistor;
            var capacitorHz = 1f / (2f * MathF.PI * feedback * FeedbackCapacitor);
            var opAmpHz = GainBandwidthHz / gain;
            opAmpCoefficient = OnePole(1f / (1f / capacitorHz + 1f / opAmpHz), highRate);
            // As on the original, turning the filter up takes more treble away.
            var filterResistor = 1500f + 100e3f * tone * tone;
            filterCoefficient = OnePole(1f / (2f * MathF.PI * filterResistor * FilterCapacitor), sampleRate);
        }

        public override void Clip(Span<float> volts)
        {
            foreach (ref var x in volts)
            {
                lowCapacitor += lowCoefficient * (x - lowCapacitor);
                highCapacitor += highCoefficient * (x - highCapacitor);
                var target = x + feedback * ((x - lowCapacitor) / LowResistor + (x - highCapacitor) / HighResistor);
                opAmp += Math.Clamp(opAmpCoefficient * (target - opAmp), -largestStep, largestStep);
                opAmp = Math.Clamp(opAmp, -SupplyVolts, SupplyVolts);
                x = DiodePair.Silicon.Solve(opAmp / DiodeResistor, 1f / DiodeResistor);
            }
        }

        public override float Filter(float volts)
        {
            filtered += filterCoefficient * (volts - filtered);
            return 1.6f * filtered;
        }

        public override void Reset() => lowCapacitor = highCapacitor = opAmp = filtered = 0f;
    }
}
