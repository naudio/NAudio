using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A BOSS Blues Driver style overdrive: two gain stages in a row, each of which rounds
/// off one side of the wave before the other, as a small valve amp does. It keeps more
/// bass and treble than a Tube Screamer. The stages are approximations of the transistor
/// circuits in the original.
/// </summary>
public sealed class BluesEffect : DriveEffect
{
    public BluesEffect()
        : base(oversampling: 8)
    {
    }

    protected override Circuit CreateCircuit(float sampleRate, float highRate) => new Blues(sampleRate, highRate);

    private sealed class Blues : Circuit
    {
        private const float FirstVolts = 2.5f;
        private const float SecondVolts = 0.8f;
        private const float Bias = 0.25f;
        private static readonly float BiasOutput = MathF.Tanh(Bias);

        private readonly float sampleRate;
        private readonly float inputCoefficient;
        private readonly float betweenCoefficient;
        private readonly float blockCoefficient;
        private readonly float bassCoefficient;
        private float firstGain;
        private float secondGain;
        private float toneCoefficient;
        private float input;
        private float between;
        private float block;
        private float bass;
        private float treble;

        public Blues(float sampleRate, float highRate)
        {
            this.sampleRate = sampleRate;
            inputCoefficient = OnePole(130f, highRate);
            betweenCoefficient = OnePole(7000f, highRate);
            blockCoefficient = OnePole(15f, sampleRate);
            bassCoefficient = OnePole(120f, sampleRate);
        }

        public override void SetKnobs(float drive, float tone)
        {
            firstGain = 2f + 28f * drive * drive;
            secondGain = 1f + 9f * drive;
            toneCoefficient = OnePole(1200f * MathF.Pow(10f, tone), sampleRate); // 1.2 to 12 kHz
        }

        public override void Clip(Span<float> volts)
        {
            foreach (ref var x in volts)
            {
                input += inputCoefficient * (x - input);
                // The second stage turns the wave over, so it rounds the opposite side.
                var first = Stage(firstGain * (x - input), FirstVolts);
                between += betweenCoefficient * (first - between);
                x = -Stage(-secondGain * between, SecondVolts);
            }
        }

        public override float Filter(float volts)
        {
            block += blockCoefficient * (volts - block);
            var x = volts - block;
            bass += bassCoefficient * (x - bass);
            treble += toneCoefficient * (x + 0.6f * bass - treble);
            return 1.25f * treble;
        }

        public override void Reset() => input = between = block = bass = treble = 0f;

        private static float Stage(float volts, float limit) => limit * (MathF.Tanh(volts / limit + Bias) - BiasOutput);
    }
}
