using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using NAudioDaw.Engine;
using NAudioSamples.Shared;

namespace NAudioDaw.ViewModels;

/// <summary>The controls to the left of a track.</summary>
public sealed class TrackViewModel : ObservableObject
{
    private static readonly Brush[] Colours =
    [
        MakeBrush(0x5F, 0xA8, 0xD9), MakeBrush(0xE0, 0x9A, 0x4F), MakeBrush(0x6F, 0xC2, 0x8B), MakeBrush(0xC9, 0x7F, 0xD0),
        MakeBrush(0xE0, 0x70, 0x6C), MakeBrush(0x58, 0xBF, 0xB8), MakeBrush(0xD6, 0xC0, 0x55), MakeBrush(0x8E, 0x8F, 0xE3),
    ];

    private readonly StudioViewModel studio;
    private Track track;
    private int index;
    private bool isArmed;
    private bool isMonitored;
    private double inputLevel;

    public TrackViewModel(StudioViewModel studio, Track track, int index)
    {
        this.studio = studio;
        this.track = track;
        this.index = index;
        Level = new KnobViewModel("Level", Project.SilentDb, Project.HighestLevelDb, () => this.track.LevelDb,
            x => studio.Adjust("Change level", Id, p => p.ChangeTrack(Id, t => t with { LevelDb = x })), KnobViewModel.FormatDecibels);
        Pan = new KnobViewModel("Pan", -1, 1, () => this.track.Pan,
            x => studio.Adjust("Change pan", Id, p => p.ChangeTrack(Id, t => t with { Pan = x })), KnobViewModel.FormatPan);
        RemoveCommand = new Command(() => studio.Do("Remove track", p => p.RemoveTrack(Id)));
    }

    public Guid Id => track.Id;

    public KnobViewModel Level { get; }

    public KnobViewModel Pan { get; }

    public Command RemoveCommand { get; }

    public Brush Colour => GetColour(index);

    public string Name
    {
        get => track.Name;
        set
        {
            if (value.Trim() is { Length: > 0 } name && name != track.Name)
                studio.Do("Rename track", p => p.ChangeTrack(Id, t => t with { Name = name }));
            Notify();
        }
    }

    public bool IsMuted
    {
        get => track.IsMuted;
        set => studio.Do(value ? "Mute" : "Unmute", p => p.ChangeTrack(Id, t => t with { IsMuted = value }));
    }

    public bool IsSoloed
    {
        get => track.IsSoloed;
        set => studio.Do(value ? "Solo" : "Unsolo", p => p.ChangeTrack(Id, t => t with { IsSoloed = value }));
    }

    /// <summary>It will be recorded. This and <see cref="IsMonitored"/> aren't part of the project.</summary>
    public bool IsArmed
    {
        get => isArmed;
        set
        {
            if (!studio.IsRecording && Set(ref isArmed, value))
                studio.OnInputsUsed(value);
            Notify();
        }
    }

    /// <summary>Its input can be heard.</summary>
    public bool IsMonitored
    {
        get => isMonitored;
        set
        {
            if (Set(ref isMonitored, value))
                studio.OnInputsUsed(value);
        }
    }

    public IReadOnlyList<InputChoice> Inputs => studio.GetInputs(track);

    public InputChoice? Input
    {
        get => Inputs.First(i => i.First == track.Input && i.IsStereo == track.IsInputStereo);
        set
        {
            // The list sets it to null while it is being replaced.
            if (value != null && !studio.IsRecording && (value.First != track.Input || value.IsStereo != track.IsInputStereo))
                studio.Do("Change input", p => p.ChangeTrack(Id, t => t with { Input = value.First, IsInputStereo = value.IsStereo }));
            Notify();
        }
    }

    public InputRoute Route => new(Id, track.Input, track.Input + (track.IsInputStereo ? 1 : 0), isMonitored);

    /// <summary>From 0 to 1.</summary>
    public double InputLevel
    {
        get => inputLevel;
        private set => Set(ref inputLevel, value);
    }

    /// <summary>Shows a new peak at once, and then lets it fall.</summary>
    public void ShowInput(float peak)
    {
        var level = isArmed || isMonitored ? Math.Clamp(1 + 20 * Math.Log10(Math.Max(peak, 1e-6)) / 60, 0, 1) : 0;
        InputLevel = Math.Max(level, inputLevel - 0.03);
    }

    public void RefreshInputs()
    {
        Notify(nameof(Inputs));
        Notify(nameof(Input));
    }

    public static Brush GetColour(int index) => Colours[index % Colours.Length];

    public void Refresh(Track newTrack, int newIndex)
    {
        if (newTrack == track && newIndex == index)
            return;
        track = newTrack;
        index = newIndex;
        Notify("");
        Level.Refresh();
        Pan.Refresh();
    }

    private static Brush MakeBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

/// <summary>An input, or two together for stereo.</summary>
public sealed record InputChoice(int First, bool IsStereo, string Name);
