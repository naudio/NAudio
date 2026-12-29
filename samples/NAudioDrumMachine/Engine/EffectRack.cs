using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.Engine;

/// <summary>The two effects that pads can send to, and the ones that the whole mix goes through.</summary>
public sealed class EffectRack
{
    /// <summary>A return level of this or less is silent.</summary>
    private const float SilentDb = -40f;

    /// <summary>Stops short of echoes that never end.</summary>
    private const float MaxFeedback = 0.9f;

    /// <summary>
    /// Far too quiet to hear, but added to every buffer. Without it the filters and echoes would die
    /// away to numbers so small that processors take much longer over them.
    /// </summary>
    private const float Floor = 1e-15f;

    private static readonly (string Name, NoteDivision Division)[] DelayTimes =
    [
        ("1/16", NoteDivision.Sixteenth),
        ("1/8 triplet", NoteDivision.TripletEighth),
        ("1/8", NoteDivision.Eighth),
        ("1/4 triplet", NoteDivision.TripletQuarter),
        ("1/8 dotted", NoteDivision.DottedEighth),
        ("1/4", NoteDivision.Quarter),
        ("1/4 dotted", NoteDivision.DottedQuarter),
    ];

    private readonly EffectUnit[] master; // an array, as going through a list with foreach allocates
    private readonly SendBus reverbBus;
    private readonly SendBus delayBus;
    private readonly Glide delayTime;
    private int delayTimeIndex = 4;
    private double tempo = 120;

    public EffectRack()
    {
        // Slow, so that a change bends the pitch of the echoes as a tape delay does, instead of clicking.
        var delay = new DelayEffect { PingPong = true, Damping = 0.35f };
        delayTime = new Glide(DelayMs, 120, ms => delay.DelayMs = ms);

        Reverb = CreateReverb();
        Delay = CreateDelay(delay);
        master = [CreateEq(), CreateDrive(), CreateCompressor()];
        reverbBus = new SendBus(Reverb);
        delayBus = new SendBus(Delay);
    }

    public EffectUnit Reverb { get; }

    public EffectUnit Delay { get; }

    /// <summary>These run in order on the whole mix.</summary>
    public IReadOnlyList<EffectUnit> Master => master;

    public IEnumerable<EffectUnit> All => [Reverb, Delay, .. Master];

    /// <summary>In beats per minute. The delay keeps in time with it.</summary>
    public double Tempo
    {
        get => tempo;
        set
        {
            tempo = value;
            delayTime.Target = DelayMs;
        }
    }

    private float DelayMs => (float)(TempoTime.Seconds(tempo, DelayTimes[delayTimeIndex].Division) * 1000);

    internal void Configure(WaveFormat format, int maxFrames)
    {
        reverbBus.Configure(format, maxFrames);
        delayBus.Configure(format, maxFrames);
        foreach (var unit in Master)
            unit.Configure(format);
    }

    /// <summary>Clears the mix, and gets it ready along with the buffers for the two sends.</summary>
    internal MixBuses Prepare(Span<float> mix)
    {
        var buses = new MixBuses(mix, reverbBus.PrepareSend(mix.Length / 2), delayBus.PrepareSend(mix.Length / 2));
        buses.Mix.Fill(Floor);
        buses.Reverb.Fill(Floor);
        buses.Delay.Fill(Floor);
        return buses;
    }

    /// <summary>Adds the reverb and delay to the mix, then puts it through the master effects.</summary>
    internal void Process(Span<float> mix)
    {
        reverbBus.ProcessReturn(mix, mix.Length / 2);
        delayBus.ProcessReturn(mix, mix.Length / 2);
        foreach (var unit in master)
            unit.Process(mix);
    }

    private static EffectUnit CreateReverb()
    {
        var reverb = new FdnReverbEffect { DecaySeconds = 1.2f, Damping = 0.4f, PreDelayMs = 10f, Size = 0.7f };
        var decay = new Glide(reverb.DecaySeconds, 50, v => reverb.DecaySeconds = v);
        var tone = new Glide(1f - reverb.Damping, 50, v => reverb.Damping = 1f - v);
        var output = new GainEffect();
        return new EffectUnit("Reverb", reverb, [decay, tone], output,
            EffectParameter.Continuous("Decay", "s", 0.2f, 5f, () => decay.Target, v => decay.Target = v),
            Percent("Tone", () => tone.Target, v => tone.Target = v),
            Level("Return", output));
    }

    private EffectUnit CreateDelay(DelayEffect delay)
    {
        var repeats = new Glide(0.35f, 20, v => delay.Feedback = v);
        var output = new GainEffect();
        return new EffectUnit("Delay", delay, [delayTime, repeats], output,
            EffectParameter.Choice("Time", [.. DelayTimes.Select(t => t.Name)], () => delayTimeIndex, SetDelayTime),
            Percent("Repeats", () => repeats.Target / MaxFeedback, v => repeats.Target = v * MaxFeedback),
            Level("Return", output));
    }

    private void SetDelayTime(int index)
    {
        delayTimeIndex = index;
        delayTime.Target = DelayMs;
    }

    private static EffectUnit CreateEq()
    {
        var eq = new ThreeBandEqEffect(bassHz: 100f, middleHz: 900f, middleQ: 0.6f, trebleHz: 6000f) { Bypass = true };
        var glides = Enumerable.Range(0, 3).Select(band => new Glide(0f, 20, v => eq.SetGain(band, v))).ToArray();
        return new EffectUnit("EQ", eq, glides, null, Band("Low", glides[0]), Band("Mid", glides[1]), Band("High", glides[2]));

        static EffectParameter Band(string name, Glide glide) => EffectParameter.Continuous(name, "dB",
            -ThreeBandEqEffect.RangeDb, ThreeBandEqEffect.RangeDb, () => glide.Target, v => glide.Target = v);
    }

    private static EffectUnit CreateDrive()
    {
        var saturation = new SaturationEffect { OversampleFactor = 4, Bypass = true };
        var drive = new Glide(6f, 20, v => saturation.DriveDb = v);
        var output = new Glide(-3f, 20, v => saturation.OutputGainDb = v);
        return new EffectUnit("Drive", saturation, [drive, output], null,
            EffectParameter.Continuous("Drive", "dB", 0f, 30f, () => drive.Target, v => drive.Target = v),
            EffectParameter.Continuous("Output", "dB", -24f, 6f, () => output.Target, v => output.Target = v));
    }

    private static EffectUnit CreateCompressor()
    {
        // The attack lets the front of each hit through.
        var compressor = new CompressorEffect { ThresholdDb = -18f, Ratio = 3f, AttackMs = 15f, ReleaseMs = 120f, Bypass = true };
        var makeUp = new Glide(3f, 20, v => compressor.MakeUpGainDb = v);
        return new EffectUnit("Compressor", compressor, [makeUp], null,
            EffectParameter.Continuous("Threshold", "dB", -40f, 0f, () => compressor.ThresholdDb, v => compressor.ThresholdDb = v),
            EffectParameter.Continuous("Ratio", ":1", 1f, 10f, () => compressor.Ratio, v => compressor.Ratio = v),
            EffectParameter.Continuous("Make-up", "dB", 0f, 18f, () => makeUp.Target, v => makeUp.Target = v));
    }

    private static EffectParameter Percent(string name, Func<float> get, Action<float> set) =>
        EffectParameter.Continuous(name, "%", 0f, 100f, () => get() * 100f, v => set(v / 100f));

    private static EffectParameter Level(string name, GainEffect output)
    {
        var level = 0f;
        return EffectParameter.Continuous(name, "dB", SilentDb, 6f, () => level, v =>
        {
            level = v;
            output.LinearGain = v <= SilentDb ? 0f : MathF.Pow(10f, v / 20f);
        });
    }
}

/// <summary>The stereo buffers that a pad's sound is added to.</summary>
internal readonly ref struct MixBuses
{
    public MixBuses(Span<float> mix, Span<float> reverb, Span<float> delay)
    {
        Mix = mix;
        Reverb = reverb;
        Delay = delay;
    }

    public Span<float> Mix { get; }

    public Span<float> Reverb { get; }

    public Span<float> Delay { get; }

    public int Frames => Mix.Length / 2;

    public MixBuses Slice(int startFrame, int frames) =>
        new(Mix.Slice(startFrame * 2, frames * 2), Reverb.Slice(startFrame * 2, frames * 2), Delay.Slice(startFrame * 2, frames * 2));
}
