using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A Klon Centaur style overdrive. Germanium diodes clip a boosted copy of the mids, and
/// the clean signal is always mixed in with it. The gain knob fades from one to the other,
/// so low settings are a nearly clean boost. The mix is an approximation of the circuit, adjusted to
/// behave like captures of a pedal of this kind.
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
        private readonly float smoothCoefficient;
        private readonly float shelfCoefficient;
        private float gain;
        private float cleanLevel;
        private float clippedLevel;
        private float trebleGain;
        private float bass;
        private float mids;
        private float smooth;
        private float shelf;

        public Steed(float sampleRate, float highRate)
        {
            bassCoefficient = OnePole(520f, highRate);
            trebleCutCoefficient = OnePole(1360f, highRate);
            smoothCoefficient = OnePole(2760f, sampleRate);
            shelfCoefficient = OnePole(830f, sampleRate);
        }

        public override void SetKnobs(float drive, float tone)
        {
            // Cubed, so that most of the gain comes in the last part of the knob's travel.
            gain = 1f + 30f * drive * drive * drive;
            cleanLevel = 1f - 0.65f * drive;
            clippedLevel = 0.26f + 0.77f * drive;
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
            smooth += smoothCoefficient * (volts - smooth);
            shelf += shelfCoefficient * (smooth - shelf);
            return 2.6f * (shelf + trebleGain * (smooth - shelf));
        }

        public override void Reset() => bass = mids = smooth = shelf = 0f;
    }
}
