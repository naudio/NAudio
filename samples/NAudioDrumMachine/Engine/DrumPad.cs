using System;
using System.Threading;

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

    /// <summary>A <see cref="LevelDb"/> of this or less is silent.</summary>
    public const float SilentDb = -60f;

    public const float HighestLevelDb = 12f;

    /// <summary>The furthest <see cref="PitchSemitones"/> goes either way.</summary>
    public const float PitchRange = 24f;

    /// <summary>How many choke groups there are.</summary>
    public const int ChokeGroups = 4;

    private readonly int defaultChokeGroup;
    private readonly float defaultReverbSend;
    private readonly float defaultDelaySend;
    private float peak;
    private volatile DrumSound sound;
    private string? customName;
    private float attackSeconds;
    private float decaySeconds;
    private float lowCut;
    private float highCut;

    public DrumPad(int number, int note, DrumSound sound, int chokeGroup = 0, float reverbSend = 0f, float delaySend = 0f)
    {
        Number = number;
        Note = note;
        DefaultSound = sound;
        this.sound = sound;
        defaultChokeGroup = chokeGroup;
        defaultReverbSend = reverbSend;
        defaultDelaySend = delaySend;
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

    /// <summary>What to call the pad: its own name if it has been given one, or that of its sound.</summary>
    public string Name => CustomName ?? Sound.Name;

    /// <summary>
    /// A name that stays with the pad when its sound changes. Null if it hasn't been given one, and
    /// a blank name is the same as none.
    /// </summary>
    public string? CustomName
    {
        get => customName;
        set
        {
            // On one line, as there is only room for that.
            var words = value?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            customName = words is { Length: > 0 } ? string.Join(' ', words) : null;
        }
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

    /// <summary>How much of the sound to send to the reverb, from 0 to 1.</summary>
    public float ReverbSend { get; set; }

    /// <summary>How much of the sound to send to the delay, from 0 to 1.</summary>
    public float DelaySend { get; set; }

    public bool IsMuted { get; set; }

    /// <summary>While any pad is soloed, only those that are can be heard. This overrides muting.</summary>
    public bool IsSoloed { get; set; }

    /// <summary>Whether muting and soloing let this pad be heard. The drum machine keeps it up to date.</summary>
    internal bool IsAudible { get; set; } = true;

    /// <summary>
    /// A hit silences any other sound in the same group, as closing a hi-hat does to an open one.
    /// 0 means no group.
    /// </summary>
    public int ChokeGroup { get; set; }

    /// <summary>Puts everything but the sound back to how it started, including the name.</summary>
    public void ResetControls()
    {
        CustomName = null;
        PitchSemitones = 0;
        AttackSeconds = 0;
        DecaySeconds = FullDecay;
        LowCut = LowestCutoff;
        HighCut = HighestCutoff;
        LevelDb = 0;
        Pan = 0;
        ChokeGroup = defaultChokeGroup;
        ReverbSend = defaultReverbSend;
        DelaySend = defaultDelaySend;
        IsMuted = false;
        IsSoloed = false;
    }

    /// <summary>The highest level of this pad in the mix since the last call.</summary>
    public float TakePeak() => Interlocked.Exchange(ref peak, 0f);

    internal void AddPeak(float level)
    {
        if (level > peak)
            Volatile.Write(ref peak, level);
    }
}
