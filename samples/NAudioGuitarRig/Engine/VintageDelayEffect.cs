using System;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// A delay with the faults of the machines that came before digital ones. Every repeat
/// loses some bass and treble, wavers in pitch and is squashed a little, so they sink
/// behind the guitar instead of competing with it.
/// </summary>
public sealed class VintageDelayEffect : AudioEffect
{
    private const float MaxDelayMs = 1200f;
    private const float Headroom = 0.5f; // where the squashing sets in

    private Channel[] channels = [];
    private Lfo? wow;
    private Lfo? flutter;

    public float DelayMs { get; set; } = 300f;

    /// <summary>How much of each repeat feeds the next, from 0 to 1. It can't run away, as loud repeats are squashed.</summary>
    public float Feedback { get; set; } = 0.35f;

    /// <summary>The slow waver in pitch, as a time in milliseconds.</summary>
    public float WowMs { get; set; }

    public float WowHz { get; init; } = 0.7f;

    /// <summary>The fast shimmer in pitch from an uneven tape transport, as a time in milliseconds.</summary>
    public float FlutterMs { get; set; }

    public float LowCutHz { get; init; } = 120f;

    public float HighCutHz { get; init; } = 4000f;

    /// <summary>
    /// If set, long delays are duller. A bucket brigade chip has a fixed number of stages, so
    /// a longer delay means a slower clock, and less treble gets through. This is the delay
    /// in milliseconds beyond which the high cut starts to fall.
    /// </summary>
    public float? DullsBeyondMs { get; init; }

    /// <summary>
    /// At 1 the repeats bounce between left and right, as if the left machine fed the right
    /// one and the right fed the left. At 0 each side keeps to itself. Values in between are
    /// for moving from one to the other without a click. No effect in mono.
    /// </summary>
    public float PingPong { get; set; }

    protected override void OnConfigure(WaveFormat format)
    {
        wow = new Lfo(format.SampleRate) { FrequencyHz = WowHz };
        flutter = new Lfo(format.SampleRate) { FrequencyHz = 6.3f };
        channels = new Channel[format.Channels];
        for (var i = 0; i < channels.Length; i++)
            channels[i] = new Channel(new DelayLine((int)(MaxDelayMs * format.SampleRate / 1000)));
    }

    protected override void ProcessBlock(Span<float> buffer)
    {
        var samplesPerMs = SampleRate / 1000f;
        var highCut = DullsBeyondMs is { } limit ? HighCutHz * MathF.Min(1f, limit / DelayMs) : HighCutHz;
        var highCoefficient = OnePole(highCut);
        var lowCoefficient = OnePole(LowCutHz);

        var crossed = channels.Length == 2 ? PingPong : 0f;

        for (var i = 0; i + channels.Length <= buffer.Length; i += channels.Length)
        {
            var waver = WowMs * wow!.Process() + FlutterMs * flutter!.Process();
            var delay = Math.Clamp((DelayMs + waver) * samplesPerMs, 1f, MaxDelayMs * samplesPerMs - 1f);
            for (var ch = 0; ch < channels.Length; ch++)
            {
                var c = channels[ch];
                var x = c.Line.Read(delay);
                c.High1 += highCoefficient * (x - c.High1);
                c.High2 += highCoefficient * (c.High1 - c.High2);
                c.Low += lowCoefficient * (c.High2 - c.Low);
                c.Input = buffer[i + ch] + Feedback * (c.High2 - c.Low);
            }
            if (crossed > 0f)
            {
                // The guitar goes into the left side only, or a sound in the middle would stay there.
                var guitar = 0.5f * (buffer[i] + buffer[i + 1]);
                var left = guitar + channels[1].Input - buffer[i + 1];
                var right = channels[0].Input - buffer[i];
                channels[0].Input += crossed * (left - channels[0].Input);
                channels[1].Input += crossed * (right - channels[1].Input);
            }
            for (var ch = 0; ch < channels.Length; ch++)
            {
                var c = channels[ch];
                c.Line.Write(Headroom * MathF.Tanh(c.Input / Headroom));
                buffer[i + ch] = c.High2 - c.Low;
            }
        }
    }

    public override void Reset()
    {
        base.Reset();
        wow?.Reset();
        flutter?.Reset();
        foreach (var channel in channels)
        {
            channel.Line.Reset();
            channel.High1 = channel.High2 = channel.Low = 0f;
        }
    }

    private float OnePole(float cornerHz) => 1f - MathF.Exp(-2f * MathF.PI * cornerHz / SampleRate);

    private sealed class Channel
    {
        public Channel(DelayLine line)
        {
            Line = line;
        }

        public DelayLine Line { get; }
        public float High1;
        public float High2;
        public float Low;
        public float Input;
    }
}
