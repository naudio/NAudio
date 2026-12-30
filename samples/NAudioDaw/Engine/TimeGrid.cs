using System;
using System.Globalization;

namespace NAudioDaw.Engine;

/// <summary>What the edges of clips line up with.</summary>
public enum GridSize
{
    Off,
    Bar,
    Beat,
    HalfBeat,
    QuarterBeat,
}

/// <summary>Converts between frames and musical time.</summary>
public readonly record struct TimeGrid(int SampleRate, double Tempo, int BeatsPerBar)
{
    public TimeGrid(Project project)
        : this(project.SampleRate, project.Tempo, project.BeatsPerBar)
    {
    }

    public double FramesPerBeat => SampleRate * 60 / Tempo;

    public double FramesPerBar => FramesPerBeat * BeatsPerBar;

    public long Snap(long frame, GridSize size)
    {
        if (size == GridSize.Off)
            return frame;
        var step = GetStep(size);
        // From the start each time, so that rounding doesn't build up.
        return (long)Math.Round(Math.Round(frame / step) * step);
    }

    /// <summary>The next step, unless it is on one already, give or take the rounding of where clips start and end.</summary>
    public long SnapForward(long frame, GridSize size)
    {
        if (size == GridSize.Off)
            return frame;
        var step = GetStep(size);
        return (long)Math.Round(Math.Ceiling((frame - 2) / step) * step);
    }

    /// <summary>The bar and beat, which both count from 1.</summary>
    public string FormatBeat(long frame)
    {
        // A beat rarely starts exactly on a frame, so it counts from the nearest one.
        var beat = (long)Math.Floor((frame + 0.5) / FramesPerBeat);
        // A count-in can start before the first bar.
        var bar = (long)Math.Floor((double)beat / BeatsPerBar);
        return $"{bar + 1}.{beat - bar * BeatsPerBar + 1}";
    }

    private double GetStep(GridSize size) => size switch
    {
        GridSize.Bar => FramesPerBar,
        GridSize.HalfBeat => FramesPerBeat / 2,
        GridSize.QuarterBeat => FramesPerBeat / 4,
        _ => FramesPerBeat,
    };

    public string FormatTime(long frame)
    {
        var tenths = Math.Max(0, frame) * 10 / SampleRate;
        return string.Create(CultureInfo.InvariantCulture, $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}");
    }
}
