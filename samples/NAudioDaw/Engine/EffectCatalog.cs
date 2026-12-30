using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NAudioSamples.Shared;

namespace NAudioDaw.Engine;

/// <summary>The effects that a project can use, and the controls that each one has.</summary>
public static class EffectCatalog
{
    public const string Reverb = "Reverb";
    public const string Delay = "Delay";
    public const string Limiter = "Limiter";

    /// <summary>A VST 3 plug-in. <see cref="EffectSlot.Plugin"/> says which.</summary>
    public const string Plugin = "VST 3";

    /// <summary>Stops short of echoes that never end.</summary>
    private const float MaxFeedback = 0.9f;

    /// <summary>How far a reverb or delay dies away before an export ends.</summary>
    private const double TailDb = 70;

    private const double LongestTailSeconds = 60;

    private static readonly (string Name, NoteDivision Division)[] DelayTimes =
    [
        ("1/16", NoteDivision.Sixteenth),
        ("1/8 triplet", NoteDivision.TripletEighth),
        ("1/8", NoteDivision.Eighth),
        ("1/4 triplet", NoteDivision.TripletQuarter),
        ("1/8 dotted", NoteDivision.DottedEighth),
        ("1/4", NoteDivision.Quarter),
        ("1/4 dotted", NoteDivision.DottedQuarter),
        ("1/2", NoteDivision.Half),
    ];

    private static readonly Dictionary<string, Func<EffectUnit>> Makers = new()
    {
        ["EQ"] = MakeEq,
        ["Compressor"] = MakeCompressor,
        ["Gate"] = MakeGate,
        ["Saturation"] = MakeSaturation,
        ["Chorus"] = MakeChorus,
        [Limiter] = MakeLimiter,
        [Reverb] = MakeReverb,
        [Delay] = MakeDelay,
    };

    /// <summary>Of each kind, only to describe its controls.</summary>
    private static readonly Dictionary<string, EffectParameter[]> Descriptions = Makers.ToDictionary(m => m.Key, m => m.Value().Parameters);

    /// <summary>The ones that can be added to a track.</summary>
    public static IReadOnlyList<string> ForTracks { get; } = ["EQ", "Compressor", "Gate", "Saturation", "Chorus", Limiter];

    public static bool IsKnown(string type) => Makers.ContainsKey(type);

    /// <summary>The controls of an effect. Only their names, limits and default values mean anything here.</summary>
    public static IReadOnlyList<EffectParameter> GetControls(string type) => type == Plugin ? [] : Descriptions[type];

    /// <summary>The value of a setting, which is only saved if it has been changed.</summary>
    public static float GetSetting(this EffectSlot slot, EffectParameter control) =>
        slot.Settings.TryGetValue(control.Name, out var value) ? Math.Clamp(value, control.Minimum, control.Maximum) : control.DefaultValue;

    internal static EffectUnit Make(EffectSlot slot, int sampleRate)
    {
        var unit = Makers[slot.Type]();
        unit.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2));
        unit.Start(GetSettings(slot));
        return unit;
    }

    internal static EffectSettings GetSettings(EffectSlot slot) =>
        new(slot.IsOn, [.. GetControls(slot.Type).Select(slot.GetSetting)]);

    /// <summary>How long the reverb and echoes can be heard for after the last clip, in frames.</summary>
    internal static long GetTail(Project project)
    {
        var seconds = project.Tracks.Any(t => !t.Effects.IsEmpty) ? 0.1 : 0.0;
        if (project.Reverb.IsOn && project.Tracks.Any(t => t.ReverbDb > Project.SilentDb))
            seconds = Math.Max(seconds, Get(project.Reverb, "Decay") * TailDb / 60 + 0.1);
        if (project.Delay.IsOn && project.Tracks.Any(t => t.DelayDb > Project.SilentDb))
        {
            var echo = TempoTime.Seconds(project.Tempo, DelayTimes[(int)Get(project.Delay, "Time")].Division);
            var feedback = Get(project.Delay, "Repeats") / 100 * MaxFeedback;
            var echoes = feedback < 0.001 ? 1 : 1 + Math.Ceiling(TailDb / (-20 * Math.Log10(feedback)));
            // An echo lasts as long as whatever made it, but that has already been counted.
            seconds = Math.Max(seconds, echo * echoes + 0.1);
        }
        return (long)(Math.Min(seconds, LongestTailSeconds) * project.SampleRate);

        static double Get(EffectSlot slot, string name) => slot.GetSetting(Descriptions[slot.Type].First(p => p.Name == name));
    }

    /// <summary>Makes one from an effect that the caller keeps. It has to be told the tempo, as it isn't one of its settings.</summary>
    internal static EffectUnit MakeDelay(DelayEffect delay)
    {
        (delay.Mix, delay.PingPong, delay.Damping, delay.TempoSync) = (1f, true, 0.35f, true);
        var time = 4;
        delay.Division = DelayTimes[time].Division;
        var repeats = new Glide(0.35f * MaxFeedback, 20, v => delay.Feedback = v);
        return new EffectUnit(delay, [repeats],
        [
            EffectParameter.Choice("Time", [.. DelayTimes.Select(t => t.Name)], () => time, i =>
            {
                time = i;
                delay.Division = DelayTimes[i].Division;
            }),
            Percent("Repeats", () => repeats.Target / MaxFeedback, v => repeats.Target = v * MaxFeedback),
        ], isSend: true);
    }

    private static EffectUnit MakeDelay() => MakeDelay(new DelayEffect());

    private static EffectUnit MakeReverb()
    {
        var reverb = new FdnReverbEffect { Mix = 1f, DecaySeconds = 1.8f, Damping = 0.4f, PreDelayMs = 15f };
        var decay = new Glide(reverb.DecaySeconds, 50, v => reverb.DecaySeconds = v);
        var tone = new Glide(1f - reverb.Damping, 50, v => reverb.Damping = 1f - v);
        return new EffectUnit(reverb, [decay, tone],
        [
            EffectParameter.Continuous("Decay", "s", 0.2f, 8f, () => decay.Target, v => decay.Target = v),
            Percent("Tone", () => tone.Target, v => tone.Target = v),
        ], isSend: true);
    }

    private static EffectUnit MakeEq()
    {
        var lowCut = new EqualizerBand { Type = EqualizerBandType.HighPass, Frequency = 20f };
        var low = EqualizerBand.LowShelf(120f, 0f);
        var mid = EqualizerBand.Peaking(1000f, 0.8f, 0f);
        var high = EqualizerBand.HighShelf(6000f, 0f);
        var eq = new Equalizer(lowCut, low, mid, high); // this fades between settings itself
        return new EffectUnit(eq, [],
        [
            Control("Low cut", "Hz", 20f, 500f, () => lowCut.Frequency, v => lowCut.Frequency = v),
            Control("Low", "dB", -15f, 15f, () => low.GainDb, v => low.GainDb = v),
            Control("Mid", "dB", -15f, 15f, () => mid.GainDb, v => mid.GainDb = v),
            Control("Mid at", "Hz", 200f, 5000f, () => mid.Frequency, v => mid.Frequency = v),
            Control("High", "dB", -15f, 15f, () => high.GainDb, v => high.GainDb = v),
        ]);

        EffectParameter Control(string name, string unit, float minimum, float maximum, Func<float> get, Action<float> set) =>
            EffectParameter.Continuous(name, unit, minimum, maximum, get, v =>
            {
                set(v);
                eq.Update();
            });
    }

    private static EffectUnit MakeCompressor()
    {
        var compressor = new CompressorEffect { ThresholdDb = -18f, Ratio = 3f, AttackMs = 15f, ReleaseMs = 120f };
        var makeUp = new Glide(0f, 20, v => compressor.MakeUpGainDb = v);
        return new EffectUnit(compressor, [makeUp],
        [
            EffectParameter.Continuous("Threshold", "dB", -50f, 0f, () => compressor.ThresholdDb, v => compressor.ThresholdDb = v),
            EffectParameter.Continuous("Ratio", ":1", 1f, 12f, () => compressor.Ratio, v => compressor.Ratio = v),
            EffectParameter.Continuous("Attack", "ms", 0.5f, 100f, () => compressor.AttackMs, v => compressor.AttackMs = v),
            EffectParameter.Continuous("Release", "ms", 20f, 1000f, () => compressor.ReleaseMs, v => compressor.ReleaseMs = v),
            EffectParameter.Continuous("Make-up", "dB", 0f, 18f, () => makeUp.Target, v => makeUp.Target = v),
        ]);
    }

    private static EffectUnit MakeGate()
    {
        var gate = new GateEffect { ThresholdDb = -45f, RangeDb = -40f, HoldMs = 50f, ReleaseMs = 150f };
        return new EffectUnit(gate, [],
        [
            EffectParameter.Continuous("Threshold", "dB", -80f, 0f, () => gate.ThresholdDb, v => gate.ThresholdDb = v),
            EffectParameter.Continuous("Reduce by", "dB", 0f, 80f, () => -gate.RangeDb, v => gate.RangeDb = -v),
            EffectParameter.Continuous("Hold", "ms", 0f, 500f, () => gate.HoldMs, v => gate.HoldMs = v),
            EffectParameter.Continuous("Release", "ms", 10f, 1000f, () => gate.ReleaseMs, v => gate.ReleaseMs = v),
        ]);
    }

    private static EffectUnit MakeSaturation()
    {
        var saturation = new SaturationEffect { OversampleFactor = 4 };
        var drive = new Glide(6f, 20, v => saturation.DriveDb = v);
        var output = new Glide(-3f, 20, v => saturation.OutputGainDb = v);
        return new EffectUnit(saturation, [drive, output],
        [
            EffectParameter.Continuous("Drive", "dB", 0f, 30f, () => drive.Target, v => drive.Target = v),
            EffectParameter.Continuous("Output", "dB", -24f, 6f, () => output.Target, v => output.Target = v),
        ]);
    }

    private static EffectUnit MakeChorus()
    {
        var chorus = new ChorusEffect { StereoPhase = 90f };
        var depth = new Glide(4f, 50, v => chorus.DepthMs = v);
        return new EffectUnit(chorus, [depth],
        [
            EffectParameter.Continuous("Rate", "Hz", 0.1f, 6f, () => chorus.RateHz, v => chorus.RateHz = v),
            // It has room for five more milliseconds than it starts with.
            EffectParameter.Continuous("Depth", "ms", 0f, 8f, () => depth.Target, v => depth.Target = v),
            Percent("Mix", () => chorus.Mix, v => chorus.Mix = v),
        ]);
    }

    private static EffectUnit MakeLimiter()
    {
        // Only as far ahead as it needs to look, as this delays the whole mix.
        var limiter = new LimiterEffect { LookaheadMs = 1.5f };
        var ceiling = new Glide(-0.3f, 20, v => limiter.CeilingDb = v);
        return new EffectUnit(limiter, [ceiling],
        [
            EffectParameter.Continuous("Ceiling", "dB", -24f, 0f, () => ceiling.Target, v => ceiling.Target = v),
            EffectParameter.Continuous("Release", "ms", 5f, 500f, () => limiter.ReleaseMs, v => limiter.ReleaseMs = v),
        ]);
    }

    private static EffectParameter Percent(string name, Func<float> get, Action<float> set) =>
        EffectParameter.Continuous(name, "%", 0f, 100f, () => get() * 100f, v => set(v / 100f));
}
