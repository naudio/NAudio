using System;

namespace NAudioDrumMachine.Engine;

/// <summary>
/// One of the pads: its sound and how to shape it. The audio thread reads these while the
/// window changes them, which is safe as each is a single value.
/// </summary>
public sealed class DrumPad
{
    public const float LowestCutoff = 20f;
    public const float HighestCutoff = 20000f;

    /// <summary>A <see cref="DecaySeconds"/> of this or more plays the whole sound.</summary>
    public const float FullDecay = 4f;

    /// <summary>The longest <see cref="AttackSeconds"/>.</summary>
    public const float SlowestAttack = 0.5f;

    private readonly int defaultChokeGroup;
    private volatile DrumSound sound;
    private float attackSeconds;
    private float decaySeconds;
    private float lowCut;
    private float highCut;

    public DrumPad(int number, int note, DrumSound sound, int chokeGroup = 0)
    {
        Number = number;
        Note = note;
        DefaultSound = sound;
        this.sound = sound;
        defaultChokeGroup = chokeGroup;
        ResetControls();
    }

    /// <summary>From 1 to 16.</summary>
    public int Number { get; }

    /// <summary>The MIDI note that plays this pad.</summary>
    public int Note { get; }

    /// <summary>The sound this pad has in the built-in kit.</summary>
    public DrumSound DefaultSound { get; }

    /// <summary>Changing this affects the next hit, not one that is still ringing.</summary>
    public DrumSound Sound
    {
        get => sound;
        set => sound = value;
    }

    public float PitchSemitones { get; set; }

    public float AttackSeconds
    {
        get => attackSeconds;
        set => attackSeconds = Math.Clamp(value, 0f, SlowestAttack);
    }

    /// <summary>How long the sound takes to fall by 60 dB.</summary>
    public float DecaySeconds
    {
        get => decaySeconds;
        set => decaySeconds = Math.Clamp(value, 0.01f, FullDecay);
    }

    /// <summary>Cutoff of the high-pass filter, in Hz.</summary>
    public float LowCut
    {
        get => lowCut;
        set => lowCut = Math.Clamp(value, LowestCutoff, HighestCutoff);
    }

    /// <summary>Cutoff of the low-pass filter, in Hz.</summary>
    public float HighCut
    {
        get => highCut;
        set => highCut = Math.Clamp(value, LowestCutoff, HighestCutoff);
    }

    public float LevelDb { get; set; }

    /// <summary>From -1 (left) to 1 (right).</summary>
    public float Pan { get; set; }

    /// <summary>
    /// A hit silences any other sound in the same group, as closing a hi-hat does to an open one.
    /// 0 means no group.
    /// </summary>
    public int ChokeGroup { get; set; }

    /// <summary>Puts everything but the sound back to how it started.</summary>
    public void ResetControls()
    {
        PitchSemitones = 0;
        AttackSeconds = 0;
        DecaySeconds = FullDecay;
        LowCut = LowestCutoff;
        HighCut = HighestCutoff;
        LevelDb = 0;
        Pan = 0;
        ChokeGroup = defaultChokeGroup;
    }
}
