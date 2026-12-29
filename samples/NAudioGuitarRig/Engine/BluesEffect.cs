using System;
using NAudioSamples.Shared;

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
        private const float Bias = 0.03f;
        private static readonly float BiasOutput = Round(Bias);

        private readonly float sampleRate;
        private readonly float inputCoefficient;
        private readonly float betweenCoefficient;
        private readonly float blockCoefficient;
        private readonly ToneFilter body;
        private float firstGain;
        private float secondGain;
        private float toneCoefficient;
        private float input;
        private float between;
        private float block;
        private (float, float) bodyState;
        private float treble;

        public Blues(float sampleRate, float highRate)
        {
            this.sampleRate = sampleRate;
            inputCoefficient = OnePole(350f, highRate);
            betweenCoefficient = OnePole(12000f, highRate);
            blockCoefficient = OnePole(15f, sampleRate);
            // The low-end weight that the original adds after its clipping.
            body = ToneFilter.Peak(134f, 0.7f, 5f, (int)sampleRate);
        }

        public override void SetKnobs(float drive, float tone)
        {
            firstGain = 2f + 58f * MathF.Pow(drive, 3.5f);
            secondGain = 2.4f + 3f * drive;
            toneCoefficient = OnePole(1300f * MathF.Pow(10f, tone), sampleRate); // 1.3 to 13 kHz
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
            Span<float> x = [volts - block];
            body.Process(x, 0, 1, ref bodyState);
            treble += toneCoefficient * (x[0] - treble);
            return 1.25f * treble;
        }

        public override void Reset()
        {
            input = between = block = treble = 0f;
            bodyState = default;
        }

        private static float Stage(float volts, float limit) => limit * (Round(volts / limit + Bias) - BiasOutput);

        /// <summary>Stays clean for longer than a tanh curve does, then flattens off sooner.</summary>
        private static float Round(float x) => x / MathF.Sqrt(MathF.Sqrt(1f + x * x * x * x));
    }
}
