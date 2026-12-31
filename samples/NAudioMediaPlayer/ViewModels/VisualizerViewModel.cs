using System;
using System.Collections.Generic;
using System.Linq;
using NAudioMediaPlayer.Engine;
using NAudioMediaPlayer.Engine.Visuals;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>Chooses what the visualizer shows.</summary>
public sealed class VisualizerViewModel(Player player, Func<bool> isPlaying, Func<TimeSpan> getLatency) : ObservableObject
{
    private const double SecondsEach = 25;

    private readonly Visualizer visualizer = new(player.WaveFormat.SampleRate);
    private readonly IReadOnlyList<Visual> visuals = Visualizer.MakeAll();
    private int index;
    private bool isAutomatic = true;
    private double shownFor;

    /// <summary>The visual being shown. A name that there isn't is ignored.</summary>
    public string Name
    {
        get => visuals[index].Name;
        set => Choose(visuals.TakeWhile(v => v.Name != value).Count() is var found && found < visuals.Count ? found : index);
    }

    /// <summary>Whether to change to another every so often.</summary>
    public bool IsAutomatic
    {
        get => isAutomatic;
        set
        {
            shownFor = 0;
            Set(ref isAutomatic, value);
        }
    }

    public void Next() => Choose((index + 1) % visuals.Count);

    public void Previous() => Choose((index + visuals.Count - 1) % visuals.Count);

    /// <summary>Call this for each picture, on the window's thread. It returns what will draw it, which can be run on another.</summary>
    /// <param name="seconds">The time since the last one.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    public Func<uint[]> Prepare(double seconds, int width, int height)
    {
        var source = isPlaying() ? player : null;
        if (source != null)
            shownFor += seconds;
        if (IsAutomatic && shownFor > SecondsEach)
            Next();
        var latency = getLatency();
        return () => visualizer.Draw(source, latency, seconds, width, height);
    }

    private void Choose(int chosen)
    {
        index = chosen;
        shownFor = 0;
        visualizer.Current = visuals[index];
        Notify(nameof(Name));
    }
}
