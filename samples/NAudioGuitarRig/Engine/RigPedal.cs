using System;
using System.Collections.Generic;
using NAudio.Effects;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// An effect dressed as a pedal: a name and a few knobs, each mapped onto the effect's
/// own properties. A pedal works in mono before the amp or in stereo after it, because
/// the effect takes its channel count from the format it is configured with.
/// </summary>
public sealed class RigPedal : IParameterized
{
    /// <summary>Stops short of 1 so the repeats always die away.</summary>
    private const float MaxFeedback = 0.9f;

    public RigPedal(string name, AudioEffect effect, params EffectParameter[] parameters)
    {
        Name = name;
        Effect = effect;
        Parameters = parameters;
    }

    public string Name { get; }

    public AudioEffect Effect { get; }

    public IReadOnlyList<EffectParameter> Parameters { get; }

    public static RigPedal CreateDrive()
    {
        var effect = new ScreamerEffect();
        return new RigPedal("Jade Drive", effect,
            Dial("Drive", () => effect.Drive, v => effect.Drive = v),
            Dial("Tone", () => effect.Tone, v => effect.Tone = v),
            Dial("Level", () => effect.Level, v => effect.Level = v));
    }

    public static RigPedal CreateDelay()
    {
        var effect = new DelayEffect { DelayMs = 380f, Feedback = 0.35f, Damping = 0.4f, Mix = 0.25f };
        return new RigPedal("Blue Echo", effect,
            EffectParameter.Continuous("Time", "ms", 40f, 1000f, () => effect.DelayMs, v => effect.DelayMs = v),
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

    /// <summary>A knob marked 0 to 10 for a property that runs from 0 to 1.</summary>
    private static EffectParameter Dial(string name, Func<float> get, Action<float> set) =>
        EffectParameter.Continuous(name, "", 0f, 10f, () => get() * 10f, v => set(v / 10f));
}
