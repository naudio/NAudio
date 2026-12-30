using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using NAudioDrumMachine.Engine;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.ViewModels;

/// <summary>A pad on screen: its name, light and knobs.</summary>
public sealed class PadViewModel : ObservableObject
{
    private const double FaderCurve = 1.6;

    // By the kind of drum in the built-in kit.
    private static readonly Brush Drum = MakeBrush(0xF0, 0x6A, 0x4B);
    private static readonly Brush Snare = MakeBrush(0xF2, 0xB6, 0x4A);
    private static readonly Brush Tom = MakeBrush(0x6F, 0xCB, 0x7D);
    private static readonly Brush Cymbal = MakeBrush(0x55, 0xBF, 0xDD);
    private static readonly Brush Percussion = MakeBrush(0xB4, 0x8A, 0xF0);

    private static readonly Brush[] Colours =
    [
        Drum, Percussion, Snare, Snare, Snare, Tom, Cymbal, Tom,
        Cymbal, Tom, Cymbal, Percussion, Percussion, Cymbal, Percussion, Cymbal,
    ];

    private readonly DrumMachine machine;
    private readonly int index;
    private int hitsSeen;
    private bool isSelected;
    private bool isDropTarget;
    private double light;
    private double level;
    private bool isSilenced;
    private bool isRenaming;
    private string newName = "";

    public PadViewModel(DrumMachine machine, int index, string key)
    {
        this.machine = machine;
        this.index = index;
        Pad = machine.Pads[index];
        Key = key;
        hitsSeen = machine.HitCount(index);
        Knobs =
        [
            new("PITCH", -DrumPad.PitchRange, DrumPad.PitchRange, 0, () => Pad.PitchSemitones, x => Pad.PitchSemitones = (float)x, () => $"{Pad.PitchSemitones:+0.0;-0.0;0.0} st"),
            // Squared, to give more room to the short times.
            new("ATTACK", 0, 1, 0, () => Math.Sqrt(Pad.AttackSeconds / DrumPad.SlowestAttack),
                x => Pad.AttackSeconds = (float)(x * x * DrumPad.SlowestAttack), () => $"{Pad.AttackSeconds * 1000:0} ms"),
            KnobViewModel.Logarithmic("DECAY", 0.03f, DrumPad.FullDecay, DrumPad.FullDecay, () => Pad.DecaySeconds, x => Pad.DecaySeconds = x,
                () => Pad.DecaySeconds >= DrumPad.FullDecay ? "Full" : Pad.DecaySeconds < 1 ? $"{Pad.DecaySeconds * 1000:0} ms" : $"{Pad.DecaySeconds:0.0} s"),
            KnobViewModel.Logarithmic("LOW CUT", DrumPad.LowestCutoff, DrumPad.HighestCutoff, DrumPad.LowestCutoff, () => Pad.LowCut, x => Pad.LowCut = x,
                () => Pad.LowCut <= DrumPad.LowestCutoff ? "Off" : Hertz(Pad.LowCut)),
            KnobViewModel.Logarithmic("HIGH CUT", DrumPad.LowestCutoff, DrumPad.HighestCutoff, DrumPad.HighestCutoff, () => Pad.HighCut, x => Pad.HighCut = x,
                () => Pad.HighCut >= DrumPad.HighestCutoff ? "Off" : Hertz(Pad.HighCut)),
            new("PAN", -1, 1, 0, () => Pad.Pan, x => Pad.Pan = (float)x, () => Math.Round(Pad.Pan * 100) switch
            {
                < 0 and var left => $"{-left} L",
                > 0 and var right => $"{right} R",
                _ => "Centre",
            }),
            LevelFader = new("LEVEL", 0, 1, ToFader(0), () => ToFader(Pad.LevelDb), x => Pad.LevelDb = FromFader(x),
                () => Pad.LevelDb <= DrumPad.SilentDb ? "Off" : $"{Pad.LevelDb:+0.0;-0.0;0.0} dB"),
        ];
        ReverbKnob = new("REVERB", 0, 1, 0, () => Pad.ReverbSend, x => Pad.ReverbSend = (float)x, () => $"{Pad.ReverbSend * 100:0}%");
        DelayKnob = new("DELAY", 0, 1, 0, () => Pad.DelaySend, x => Pad.DelaySend = (float)x, () => $"{Pad.DelaySend * 100:0}%");
        foreach (var knob in Knobs)
            knob.Changed += () => Notify(nameof(Shape));
        HitCommand = new Command(() => Hit(DrumPattern.NormalHit));
    }

    public DrumPad Pad { get; }

    public int Number => Pad.Number;

    /// <summary>The key on the computer's keyboard that plays this pad.</summary>
    public string Key { get; }

    public string Name => Pad.Name;

    /// <summary>Which sound is loaded, whatever the pad is called.</summary>
    public string SoundText => Sound.Path is { } path ? Path.GetFileName(path) : $"Built-in: {Sound.Name}";

    public string PadHint => $"{Name}\n{SoundText}\n\nClick to play. Drop audio files here to load them.";

    public string StripHint => $"{Name}\n{SoundText}\n\nClick to play. Double-click to rename.";

    /// <summary>Whether the name is being edited.</summary>
    public bool IsRenaming
    {
        get => isRenaming;
        private set => Set(ref isRenaming, value);
    }

    /// <summary>The text in the box while <see cref="IsRenaming"/>.</summary>
    public string NewName
    {
        get => newName;
        set => Set(ref newName, value);
    }

    public DrumSound Sound => Pad.Sound;

    /// <summary>Whether the sound came from a folder, so there could be others to step through.</summary>
    public bool CanBrowse => Sound.Path != null;

    public string Details => $"{(Sound.Right == null ? "Mono" : "Stereo")}, {Sound.SampleRate / 1000.0:0.#} kHz, {Sound.Seconds:0.00} s, MIDI note {Pad.Note}";

    public Brush Colour => Colours[index];

    public IReadOnlyList<KnobViewModel> Knobs { get; }

    /// <summary>The same control as the last of the <see cref="Knobs"/>, for the mixer.</summary>
    public KnobViewModel LevelFader { get; }

    public KnobViewModel ReverbKnob { get; }

    public KnobViewModel DelayKnob { get; }

    public bool IsMuted
    {
        get => Pad.IsMuted;
        set
        {
            Pad.IsMuted = value;
            Notify();
        }
    }

    public bool IsSoloed
    {
        get => Pad.IsSoloed;
        set
        {
            Pad.IsSoloed = value;
            Notify();
        }
    }

    /// <summary>Whether this pad can't be heard because it is muted or another is soloed.</summary>
    public bool IsSilenced
    {
        get => isSilenced;
        private set => Set(ref isSilenced, value);
    }

    /// <summary>The pad's level in the mix, from 0 to 1 over the top 60 dB.</summary>
    public double Level
    {
        get => level;
        private set => Set(ref level, value);
    }

    public static IReadOnlyList<string> ChokeGroups { get; } = ["None", "1", "2", "3", "4"];

    public int ChokeGroup
    {
        get => Pad.ChokeGroup;
        set
        {
            Pad.ChokeGroup = value;
            Notify();
        }
    }

    /// <summary>What <see cref="Controls.WaveformView"/> needs in order to draw the envelope.</summary>
    public SoundShape Shape => new(Sound, Pad.PitchSemitones, Pad.AttackSeconds, Pad.DecaySeconds);

    public Command HitCommand { get; }

    public bool IsSelected
    {
        get => isSelected;
        set => Set(ref isSelected, value);
    }

    /// <summary>Whether a file is being dragged over this pad.</summary>
    public bool IsDropTarget
    {
        get => isDropTarget;
        set => Set(ref isDropTarget, value);
    }

    /// <summary>How brightly the pad is lit, from 0 to 1.</summary>
    public double Light
    {
        get => light;
        private set => Set(ref light, value);
    }

    /// <summary>Raised when the pad is played with <see cref="Hit"/>, so that it can be shown.</summary>
    public event Action<PadViewModel>? Played;

    public void Hit(int velocity)
    {
        machine.Hit(index, velocity);
        Played?.Invoke(this);
    }

    public void Audition()
    {
        machine.Audition(index);
        Played?.Invoke(this);
    }

    /// <summary>
    /// Lights the pad if it has been hit since the last call, and otherwise lets it fade. Moves
    /// its meter too.
    /// </summary>
    public void Update()
    {
        Level = MachineViewModel.MoveMeter(Level, Pad.TakePeak());
        IsSilenced = !Pad.IsAudible;
        var hits = machine.HitCount(index);
        Light = hits != hitsSeen ? 1 : Light < 0.02 ? 0 : Light * 0.85;
        hitsSeen = hits;
    }

    public void StartRenaming()
    {
        NewName = Name;
        IsRenaming = true;
    }

    /// <summary>Stops editing the name. A blank one goes back to the name of the sound.</summary>
    public void FinishRenaming(bool save)
    {
        if (!IsRenaming)
            return;
        IsRenaming = false;
        // Left as it was, the name should still follow the sound.
        if (!save || NewName == Name)
            return;
        Pad.CustomName = NewName;
        NotifyName();
    }

    public void Load(DrumSound sound)
    {
        Pad.Sound = sound;
        NotifySound();
    }

    /// <summary>Goes back to the built-in sound and settings.</summary>
    public void Reset()
    {
        Pad.ResetControls();
        Pad.Sound = Pad.DefaultSound;
        Refresh();
    }

    /// <summary>Shows the pad as it is now, after something else has changed it.</summary>
    public void Refresh()
    {
        foreach (var knob in Knobs)
            knob.Refresh();
        ReverbKnob.Refresh();
        DelayKnob.Refresh();
        Notify(nameof(IsMuted));
        Notify(nameof(IsSoloed));
        Notify(nameof(ChokeGroup));
        NotifySound();
    }

    private void NotifySound()
    {
        Notify(nameof(Sound));
        Notify(nameof(SoundText));
        NotifyName();
        Notify(nameof(Details));
        Notify(nameof(CanBrowse));
        Notify(nameof(Shape));
    }

    private void NotifyName()
    {
        Notify(nameof(Name));
        Notify(nameof(PadHint));
        Notify(nameof(StripHint));
    }

    // Gives most of a fader's travel to the levels that matter, as on a real mixer.
    private static double ToFader(float decibels) =>
        1 - Math.Pow((DrumPad.HighestLevelDb - decibels) / (DrumPad.HighestLevelDb - DrumPad.SilentDb), 1 / FaderCurve);

    private static float FromFader(double position) => position <= 0
        ? DrumPad.SilentDb
        : (float)(DrumPad.HighestLevelDb - Math.Pow(1 - position, FaderCurve) * (DrumPad.HighestLevelDb - DrumPad.SilentDb));

    private static string Hertz(float hz) => hz < 1000 ? $"{hz:0} Hz" : $"{hz / 1000:0.0} kHz";

    private static SolidColorBrush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>A sound, and the pad settings that change its outline.</summary>
public sealed record SoundShape(DrumSound Sound, float PitchSemitones, float AttackSeconds, float DecaySeconds);
