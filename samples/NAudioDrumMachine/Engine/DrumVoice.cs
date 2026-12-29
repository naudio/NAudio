using System;
using NAudio.Dsp;

namespace NAudioDrumMachine.Engine;

/// <summary>Plays one hit: the sample at the right pitch, then the envelope, filters, level and pan.</summary>
internal sealed class DrumVoice
{
    /// <summary>Settings are picked up this often, so that a knob can be turned while a sound rings.</summary>
    private const int BlockFrames = 32;
    private const float ChokeSeconds = 0.02f; // to fall by 100 dB, so it is quiet within a few milliseconds
    private const float FilterQ = 0.707f;

    private static readonly SampleSource Silence = new(new float[1], 48000);

    private readonly int sampleRate;
    private readonly DahdsrEnvelope envelope;
    private readonly Channel left;
    private readonly Channel right;
    private readonly float[] leftBlock = new float[BlockFrames];
    private readonly float[] rightBlock = new float[BlockFrames];
    private DrumPad? pad;
    private double rateRatio;
    private bool isStereo;
    private float velocityGain;
    private float leftGain;
    private float rightGain;

    public DrumVoice(int sampleRate)
    {
        this.sampleRate = sampleRate;
        envelope = new DahdsrEnvelope(sampleRate) { ReleaseSeconds = ChokeSeconds };
        left = new Channel(sampleRate);
        right = new Channel(sampleRate);
    }

    public bool IsActive => pad != null;

    /// <summary>When this hit started, counting hits, to find the oldest.</summary>
    public long Order { get; private set; }

    public void Start(DrumPad newPad, int velocity, long order)
    {
        var sound = newPad.Sound;
        pad = newPad;
        Order = order;
        rateRatio = (double)sound.SampleRate / sampleRate;
        isStereo = sound.Right != null;
        left.Start(sound.Left);
        right.Start(sound.Right ?? Silence);

        var decay = newPad.DecaySeconds;
        envelope.Reset();
        envelope.AttackSeconds = newPad.AttackSeconds;
        envelope.DecaySeconds = decay * 100 / 60; // the envelope measures a fall of 100 dB
        envelope.SustainLevel = decay >= DrumPad.FullDecay ? 1f : 0f;
        envelope.Gate(true);

        velocityGain = velocity * velocity / (127f * 127f);
        (leftGain, rightGain) = Gains(newPad);
    }

    /// <summary>Fades out quickly if this hit is in the given group.</summary>
    public void Choke(int group)
    {
        if (pad != null && pad.ChokeGroup == group)
            envelope.Gate(false);
    }

    /// <summary>Adds this hit to a stereo mix.</summary>
    public void Mix(Span<float> mix)
    {
        while (pad != null && !mix.IsEmpty)
        {
            var frames = Math.Min(BlockFrames, mix.Length / 2);
            MixBlock(pad, mix[..(frames * 2)], frames);
            mix = mix[(frames * 2)..];
        }
    }

    private void MixBlock(DrumPad current, Span<float> mix, int frames)
    {
        var increment = rateRatio * Math.Pow(2, current.PitchSemitones / 12);
        var l = leftBlock.AsSpan(0, frames);
        left.Read(l, increment, current);
        var r = l;
        if (isStereo)
        {
            r = rightBlock.AsSpan(0, frames);
            right.Read(r, increment, current);
        }

        // The gains slide to their new values over the block, which avoids clicks.
        var (leftTarget, rightTarget) = Gains(current);
        var leftStep = (leftTarget - leftGain) / frames;
        var rightStep = (rightTarget - rightGain) / frames;
        for (var i = 0; i < frames; i++)
        {
            leftGain += leftStep;
            rightGain += rightStep;
            var level = envelope.Process();
            mix[i * 2] += l[i] * level * leftGain;
            mix[i * 2 + 1] += r[i] * level * rightGain;
        }

        var hasDecayed = envelope.Stage == DahdsrEnvelope.EnvelopeStage.Sustain && envelope.Output == 0f;
        if (left.HasEnded || hasDecayed || envelope.IsFinished)
            pad = null;
    }

    private (float Left, float Right) Gains(DrumPad current)
    {
        var gain = velocityGain * MathF.Pow(10f, current.LevelDb / 20f);
        // Constant power, scaled so that the centre leaves the level alone.
        var angle = (Math.Clamp(current.Pan, -1f, 1f) + 1f) * MathF.PI / 4f;
        return (gain * MathF.Sqrt(2f) * MathF.Cos(angle), gain * MathF.Sqrt(2f) * MathF.Sin(angle));
    }

    /// <summary>The sample reader and filters for one side.</summary>
    private sealed class Channel
    {
        private readonly int sampleRate;
        private readonly InterpolatingSampleReader reader = new(Silence);
        private readonly BiQuadFilter highPass;
        private readonly BiQuadFilter lowPass;
        private float lowCut;
        private float highCut;

        public Channel(int sampleRate)
        {
            this.sampleRate = sampleRate;
            highPass = BiQuadFilter.HighPassFilter(sampleRate, DrumPad.LowestCutoff, FilterQ);
            lowPass = BiQuadFilter.LowPassFilter(sampleRate, 1000f, FilterQ);
        }

        public bool HasEnded => reader.Ended;

        public void Start(SampleSource source)
        {
            reader.Reset(source);
            highPass.ResetState();
            lowPass.ResetState();
            lowCut = DrumPad.LowestCutoff;
            highCut = DrumPad.HighestCutoff;
        }

        public void Read(Span<float> block, double increment, DrumPad pad)
        {
            block[reader.Read(block, increment)..].Clear();
            // A filter is left out until its knob is moved, so a pad starts with its sound untouched.
            if (pad.LowCut != lowCut)
            {
                lowCut = pad.LowCut;
                highPass.UpdateHighPassFilter(sampleRate, Math.Min(lowCut, sampleRate * 0.45f), FilterQ);
            }
            if (pad.HighCut != highCut)
            {
                highCut = pad.HighCut;
                lowPass.UpdateLowPassFilter(sampleRate, Math.Min(highCut, sampleRate * 0.45f), FilterQ);
            }
            if (lowCut > DrumPad.LowestCutoff)
                highPass.Transform(block, block);
            if (highCut < DrumPad.HighestCutoff)
                lowPass.Transform(block, block);
        }
    }
}
