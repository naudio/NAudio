using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.Engine;

/// <summary>Every pedal that can go on the board.</summary>
public static class PedalCatalog
{
    /// <summary>Stops short of 1 so the repeats always die away.</summary>
    private const float MaxFeedback = 0.9f;

    public const string AmpToneName = "Amp Tone";

    /// <summary>The switch that spreads a pedal between the speakers. It does nothing before the amp, which is mono.</summary>
    public const string StereoName = "Stereo";

    private static readonly (string Name, Func<RigPedal> Create)[] Pedals =
    [
        ("Silver Press", CreateCompressor),
        ("Jade Drive", CreateDrive),
        ("Golden Steed", CreateSteed),
        ("Sky Blues", CreateBlues),
        ("Black Rodent", CreateRodent),
        ("White Lines", CreateEqualizer),
        ("Amber Phase", CreatePhaser),
        ("Aqua Chorus", CreateChorus),
        ("Coral Vibrato", CreateVibrato),
        ("Crimson Trem", CreateTremolo),
        ("Blue Echo", CreateDelay),
        ("Rust Tape", CreateTapeEcho),
        ("Cocoa Bucket", CreateBucketBrigade),
        ("Moss Room", CreateRoom),
        ("Violet Hall", CreateReverb),
        ("Mint Spring", CreateSpring),
        ("Pearl Plate", CreatePlate),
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
        pedal.SetState(state);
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
        var width = StereoWidth(v => effect.StereoPhase = v);
        return new RigPedal("Amber Phase", effect, [resonance, width],
            EffectParameter.Continuous("Rate", "Hz", 0.1f, 5f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Resonance", resonance),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v),
            StereoSwitch(width));
    }

    public static RigPedal CreateChorus()
    {
        // ChorusEffect sizes its delay line when it is configured, with 5 ms to spare, so
        // a depth of up to 5 ms always fits.
        var effect = new ChorusEffect { BaseDelayMs = 7f, RateHz = 0.8f };
        var depth = Smooth(0.5f, v => effect.DepthMs = v * 5f);
        var width = StereoWidth(v => effect.StereoPhase = v);
        return new RigPedal("Aqua Chorus", effect, [depth, width],
            EffectParameter.Continuous("Rate", "Hz", 0.1f, 5f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Depth", depth),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v),
            StereoSwitch(width));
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
        var width = StereoWidth(v => effect.StereoPhase = v);
        return new RigPedal("Crimson Trem", effect, [depth, width],
            EffectParameter.Continuous("Rate", "Hz", 0.5f, 12f, () => effect.RateHz, v => effect.RateHz = v),
            Dial("Depth", depth),
            StereoSwitch(width));
    }

    public static RigPedal CreateDelay()
    {
        var effect = new DelayEffect { Feedback = 0.35f, Damping = 0.4f, Mix = 0.25f };
        var time = SlowTime(380f, v => effect.DelayMs = v);
        return new RigPedal("Blue Echo", effect, [time],
            EffectParameter.Continuous("Time", "ms", 40f, 1000f, () => time.Target, v => time.Target = v),
            Dial("Repeats", () => effect.Feedback / MaxFeedback, v => effect.Feedback = v * MaxFeedback),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v),
            EffectParameter.Toggle(StereoName, () => effect.PingPong, v => effect.PingPong = v));
    }

    /// <summary>
    /// The amp's own knobs. A capture is of an amp at one setting, so these don't copy the circuit of
    /// any particular amp: they shape what comes out of the capture. They work just like a pedal's, but are always there, so they aren't
    /// in the list of pedals.
    /// </summary>
    public static RigPedal CreateAmpTone()
    {
        var effect = new ThreeBandEqEffect(150f, 550f, 0.6f, 2200f);
        var glides = new Glide[3];
        for (var i = 0; i < glides.Length; i++)
        {
            var band = i;
            glides[i] = Smooth(0.5f, v => effect.SetGain(band, (v - 0.5f) * 2f * ThreeBandEqEffect.RangeDb));
        }
        return new RigPedal(AmpToneName, effect, glides, Dial("Bass", glides[0]), Dial("Middle", glides[1]), Dial("Treble", glides[2]));
    }

    /// <summary>Seven sliders and a level, for finer changes than the amp's tone controls can make.</summary>
    public static RigPedal CreateEqualizer()
    {
        var effect = new GraphicEqEffect();
        var glides = new Glide[GraphicEqEffect.Frequencies.Count + 1];
        var sliders = new EffectParameter[glides.Length];
        for (var i = 0; i < glides.Length; i++)
        {
            var band = i;
            var isLevel = band == GraphicEqEffect.Frequencies.Count;
            var glide = Smooth(0f, isLevel ? effect.SetLevel : v => effect.SetGain(band, v));
            glides[i] = glide;
            var name = isLevel ? "Level" : GraphicEqEffect.Frequencies[band] is >= 1000 and var hz ? $"{hz / 1000:0.0}k" : $"{GraphicEqEffect.Frequencies[band]:0}";
            sliders[i] = EffectParameter.Continuous(name, "dB", -15f, 15f, () => glide.Target, v => glide.Target = v);
        }
        return new RigPedal("White Lines", effect, glides, sliders);
    }

    /// <summary>A tape machine. Age brings on the wobble of a worn transport.</summary>
    public static RigPedal CreateTapeEcho()
    {
        var effect = new VintageDelayEffect { LowCutHz = 150f, HighCutHz = 4500f, WowHz = 0.6f, Mix = 0.28f };
        var time = SlowTime(360f, effect);
        var age = Smooth(0.35f, v => { effect.WowMs = 2.5f * v; effect.FlutterMs = 0.12f * v; });
        var pingPong = Smooth(0f, v => effect.PingPong = v);
        return new RigPedal("Rust Tape", effect, [time, age, pingPong],
            DelayTime(time, 60f, 1000f),
            Repeats(effect),
            Dial("Age", age),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v),
            StereoSwitch(pingPong, 1f));
    }

    /// <summary>An analogue delay, which gets duller as the time gets longer.</summary>
    public static RigPedal CreateBucketBrigade()
    {
        var effect = new VintageDelayEffect { LowCutHz = 90f, HighCutHz = 4200f, DullsBeyondMs = 180f, WowHz = 1.1f, Mix = 0.35f };
        var time = SlowTime(300f, effect);
        var modulation = Smooth(0.2f, v => effect.WowMs = 1.5f * v);
        var pingPong = Smooth(0f, v => effect.PingPong = v);
        return new RigPedal("Cocoa Bucket", effect, [time, modulation, pingPong],
            DelayTime(time, 30f, 600f),
            Repeats(effect),
            Dial("Mod", modulation),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v),
            StereoSwitch(pingPong, 1f));
    }

    public static RigPedal CreateRoom()
    {
        var effect = new FdnReverbEffect { Size = 0.35f, DecaySeconds = 0.5f, Damping = 0.5f, PreDelayMs = 4f, ModulationDepthMs = 0.15f, Mix = 0.25f };
        return new RigPedal("Moss Room", effect,
            EffectParameter.Continuous("Decay", "s", 0.2f, 1.2f, () => effect.DecaySeconds, v => effect.DecaySeconds = v),
            Dial("Tone", () => 1f - effect.Damping, v => effect.Damping = 1f - v),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v));
    }

    /// <summary>The knobs are those of a fifties reverb tank: Dwell is how hard the springs are driven.</summary>
    public static RigPedal CreateSpring()
    {
        var effect = new RecordedReverbEffect(AmpCatalog.SpringReverb) { Mix = 0.25f };
        var dwell = Smooth(0.3f, v => effect.Dwell = v);
        return new RigPedal("Mint Spring", effect, [dwell],
            Dial("Dwell", dwell),
            Dial("Tone", () => effect.Tone, v => effect.Tone = v),
            Dial("Mix", () => effect.Mix, v => effect.Mix = v));
    }

    public static RigPedal CreatePlate()
    {
        var effect = new RecordedReverbEffect(AmpCatalog.PlateReverb) { Tone = 0.8f, Mix = 0.22f };
        var preDelay = new Glide(10f, 60, v => effect.PreDelayMs = v);
        return new RigPedal("Pearl Plate", effect, [preDelay],
            EffectParameter.Continuous("Pre-delay", "ms", 0f, 100f, () => preDelay.Target, v => preDelay.Target = v),
            Dial("Tone", () => effect.Tone, v => effect.Tone = v),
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

    /// <summary>
    /// Slow enough to bend the pitch of the echoes, as turning this knob on a tape or
    /// analogue delay does.
    /// </summary>
    private static Glide SlowTime(float milliseconds, Action<float> apply) => new(milliseconds, 120, apply);

    private static Glide SlowTime(float milliseconds, VintageDelayEffect effect) => SlowTime(milliseconds, v => effect.DelayMs = v);

    private static EffectParameter DelayTime(Glide time, float shortest, float longest) =>
        EffectParameter.Continuous("Time", "ms", shortest, longest, () => time.Target, v => time.Target = v);

    /// <summary>Reaches the point where the echoes keep going by themselves, which these pedals are loved for.</summary>
    private static EffectParameter Repeats(VintageDelayEffect effect) =>
        Dial("Repeats", () => effect.Feedback / 1.1f, v => effect.Feedback = v * 1.1f);

    /// <summary>The knobs are named as they are on the pedal that inspired each one.</summary>
    private static RigPedal MakeDrive(string name, DriveEffect effect, string drive, string tone, string level) =>
        new(name, effect,
            Dial(drive, () => effect.Drive, v => effect.Drive = v),
            Dial(tone, () => effect.Tone, v => effect.Tone = v),
            Dial(level, () => effect.Level, v => effect.Level = v));

    private static Glide Smooth(float value, Action<float> apply) => new(value, 20, apply);

    private static EffectParameter Dial(string name, Glide glide) => Dial(name, () => glide.Target, v => glide.Target = v);

    /// <summary>The angle between the sweeps of the two sides. It changes slowly, as it bends the pitch of a chorus.</summary>
    private static Glide StereoWidth(Action<float> apply) => new(0f, 150, apply);

    /// <summary>The usual angle makes one side sweep up as the other sweeps down.</summary>
    private static EffectParameter StereoSwitch(Glide width, float widest = 180f) =>
        EffectParameter.Toggle(StereoName, () => width.Target > 0f, on => width.Target = on ? widest : 0f);

    /// <summary>A knob marked 0 to 10 for a property that runs from 0 to 1.</summary>
    private static EffectParameter Dial(string name, Func<float> get, Action<float> set) =>
        EffectParameter.Continuous(name, "", 0f, 10f, () => get() * 10f, v => set(v / 10f));
}
