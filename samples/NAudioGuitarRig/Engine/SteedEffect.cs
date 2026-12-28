using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A Klon Centaur style overdrive. Germanium diodes clip a boosted copy of the mids, and
/// the clean signal is always mixed in with it. The gain knob fades from one to the other,
/// so low settings are a nearly clean boost. The mix is an approximation of the circuit.
/// </summary>
public sealed class SteedEffect : DriveEffect
{
    public SteedEffect()
        : base(oversampling: 8)
    {
    }

    protected override Circuit CreateCircuit(float sampleRate, float highRate) => new Steed(sampleRate, highRate);

    private sealed class Steed : Circuit
    {
        private const float DiodeResistor = 1000f;

        private readonly float bassCoefficient;
        private readonly float trebleCutCoefficient;
        private readonly float shelfCoefficient;
        private float gain;
        private float cleanLevel;
        private float clippedLevel;
        private float trebleGain;
        private float bass;
        private float mids;
        private float shelf;

        public Steed(float sampleRate, float highRate)
        {
            bassCoefficient = OnePole(300f, highRate);
            trebleCutCoefficient = OnePole(5000f, highRate);
            shelfCoefficient = OnePole(1000f, sampleRate);
        }

        public override void SetKnobs(float drive, float tone)
        {
            gain = 3f + 110f * drive * drive;
            cleanLevel = 1f - 0.65f * drive;
            clippedLevel = 0.25f + 1.5f * drive;
            trebleGain = MathF.Pow(10f, (tone - 0.5f) * 20f / 20f); // 10 dB either way
        }

        public override void Clip(Span<float> volts)
        {
            foreach (ref var x in volts)
            {
                bass += bassCoefficient * (x - bass);
                mids += trebleCutCoefficient * (gain * (x - bass) - mids);
                var clipped = DiodePair.Germanium.Solve(mids / DiodeResistor, 1f / DiodeResistor);
                x = cleanLevel * x + clippedLevel * clipped;
            }
        }

        public override float Filter(float volts)
        {
            shelf += shelfCoefficient * (volts - shelf);
            return 2.6f * (shelf + trebleGain * (volts - shelf));
        }

        public override void Reset() => bass = mids = shelf = 0f;
    }
}
