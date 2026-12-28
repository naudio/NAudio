using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;

namespace NAudioGuitarRig.Engine;

/// <summary>Every pedal that can go on the board.</summary>
public static class PedalCatalog
{
    /// <summary>Stops short of 1 so the repeats always die away.</summary>
    private const float MaxFeedback = 0.9f;

    private static readonly (string Name, Func<RigPedal> Create)[] Pedals =
    [
        ("Silver Press", CreateCompressor),
        ("Jade Drive", CreateDrive),
        ("Golden Steed", CreateSteed),
        ("Sky Blues", CreateBlues),
        ("Black Rodent", CreateRodent),
        ("Amber Phase", CreatePhaser),
        ("Aqua Chorus", CreateChorus),
        ("Coral Vibrato", CreateVibrato),
        ("Crimson Trem", CreateTremolo),
        ("Blue Echo", CreateDelay),
        ("Violet Hall", CreateReverb),
    ];

    public static IReadOnlyList<string> Names { get; } = [.. Pedals.Select(p => p.Name)];

    public static RigPedal Create(string name) => Pedals.First(p => p.Name == name).Create();

    /// <summary>
    /// Makes a pedal with saved settings, or returns null if there is no such pedal. Knobs
    /// that weren't saved keep their defaults.
    /// </summary>
    public static RigPedal? Create(PedalState state)
    {
        if (!Names.Contains(state.Name))
            return null;
        var pedal = Create(state.Name);
        pedal.IsOn = state.IsOn;
        foreach (var knob in pedal.Parameters)
        {
            if (state.Knobs?.TryGetValue(knob.Name, out var value) == true)
                knob.Value = Math.Clamp(value, knob.Minimum, knob.Maximum);
        }
        return pedal;
    }

    /// <summary>A one-knob style compressor: Sustain lowers the threshold and makes up the lost level.</summary>
    public static RigPedal CreateCompressor()
    {
        var effect = new CompressorEffect { Ratio = 4f, KneeDb = 8f, AttackMs = 8f, ReleaseMs = 180f };
        var sustain = 0f;
        var level = 0f;
        var sustainGlide = Smooth(0.4f, v => { sustain = v; Update(); });
        var levelGlide = Smooth(0.5f, v => { level = v; Update(); });
        return new RigPedal("Silver Press", effect, [sustainGlide, levelGlide],
            Dial("Sustain", sustainGlide),
            EffectParameter.Continuous("Attack", "ms", 1f, 40f, () => effect.AttackMs, v => effect.AttackMs = v),
            Dial("Level", levelGlide));

        void Update()
        {
            effect.ThresholdDb = -20f - 25f * sustain;
            effect.MakeUpGainDb = 1f + 11f * sustain + 24f * (level - 0.5f);
        }
    }

    public static RigPedal CreateDrive() => MakeDrive("Jade Drive", new ScreamerEffect(), "Drive", "Tone", "Level");

    public static RigPedal CreateSteed() => MakeDrive("Golden Steed", new SteedEffect(), "Gain", "Treble", "Output");

    public static RigPedal CreateBlues() => MakeDrive("Sky Blues", new BluesEffect(), "Gain", "Tone", "Level");

    public static RigPedal CreateRodent() => MakeDrive("Black Rodent", new RodentEffect(), "Distortion", "Filter", "Volume");

    public static RigPedal CreatePhaser()
    {
        var effect = new PhaserEffect { Stages = 4, MinFrequency = 200f, MaxFrequency = 1800f, RateHz = 0.6f };
        var resonance = Smooth(0.25f, v => effect.Feedback = v * 0.8f);
        return new RigPedal("Amber Phase", effect, [resonance],
            EffectParameter.Continuous("Rate", "Hz", 0.1f, 5f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Resonance", resonance),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v));
    }

    public static RigPedal CreateChorus()
    {
        // ChorusEffect sizes its delay line when it is configured, with 5 ms to spare, so
        // a depth of up to 5 ms always fits.
        var effect = new ChorusEffect { BaseDelayMs = 7f, RateHz = 0.8f };
        var depth = Smooth(0.5f, v => effect.DepthMs = v * 5f);
        return new RigPedal("Aqua Chorus", effect, [depth],
            EffectParameter.Continuous("Rate", "Hz", 0.1f, 5f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Depth", depth),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v));
    }

    /// <summary>A chorus without the dry signal, which leaves only the pitch wobble.</summary>
    public static RigPedal CreateVibrato()
    {
        var effect = new ChorusEffect { BaseDelayMs = 1f, RateHz = 5f, Mix = 1f };
        var depth = Smooth(0.35f, v => effect.DepthMs = v * 3f);
        return new RigPedal("Coral Vibrato", effect, [depth],
            EffectParameter.Continuous("Rate", "Hz", 0.5f, 10f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Depth", depth));
    }

    public static RigPedal CreateTremolo()
    {
        var effect = new TremoloEffect { RateHz = 5f };
        var depth = Smooth(0.6f, v => effect.Depth = v);
        return new RigPedal("Crimson Trem", effect, [depth],
            EffectParameter.Continuous("Rate", "Hz", 0.5f, 12f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Depth", depth));
    }

    public static RigPedal CreateDelay()
    {
        var effect = new DelayEffect { Feedback = 0.35f, Damping = 0.4f, Mix = 0.25f };
        // Slow enough to bend the pitch of the echoes, as turning this knob on a tape or analogue delay does.
        var time = new Glide(380f, 120, v => effect.DelayMs = v);
        return new RigPedal("Blue Echo", effect, [time],
            EffectParameter.Continuous("Time", "ms", 40f, 1000f, () => time.Target, v => time.Target = v),
            Dial("Repeats", () => effect.Feedback / MaxFeedback, v => effect.Feedback = v * MaxFeedback),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v));
    }

    public static RigPedal CreateReverb()
    {
        var effect = new FdnReverbEffect { DecaySeconds = 1.8f, Damping = 0.45f, PreDelayMs = 15f, Mix = 0.2f };
        return new RigPedal("Violet Hall", effect,
            EffectParameter.Continuous("Decay", "s", 0.3f, 8f, () => effect.DecaySeconds, v => effect.DecaySeconds = v),
            Dial("Tone", () => 1f - effect.Damping, v => effect.Damping = 1f - v),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v));
    }

    /// <summary>The knobs are named as they are on the pedal that inspired each one.</summary>
    private static RigPedal MakeDrive(string name, DriveEffect effect, string drive, string tone, string level) =>
        new(name, effect,
            Dial(drive, () => effect.Drive, v => effect.Drive = v),
            Dial(tone, () => effect.Tone, v => effect.Tone = v),
            Dial(level, () => effect.Level, v => effect.Level = v));

    private static Glide Smooth(float value, Action<float> apply) => new(value, 20, apply);

    private static EffectParameter Dial(string name, Glide glide) => Dial(name, () => glide.Target, v => glide.Target = v);

    /// <summary>A knob marked 0 to 10 for a property that runs from 0 to 1.</summary>
    private static EffectParameter Dial(string name, Func<float> get, Action<float> set) =>
        EffectParameter.Continuous(name, "", 0f, 10f, () => get() * 10f, v => set(v / 10f));
}
