using System;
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
