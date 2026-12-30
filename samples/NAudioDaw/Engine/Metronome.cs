using System;

namespace NAudioDaw.Engine;

/// <summary>Clicks on every beat, higher on the first of each bar.</summary>
internal sealed class Metronome
{
    private readonly float[] bar;
    private readonly float[] beat;

    public Metronome(int sampleRate)
    {
        bar = MakeClick(sampleRate, 1600);
        beat = MakeClick(sampleRate, 1000);
    }

    /// <summary>Adds the clicks for part of the timeline, which can start before zero for a count-in.</summary>
    public void Mix(Span<float> output, long position, TimeGrid grid)
    {
        var end = position + output.Length / 2;
        for (var i = (long)Math.Floor((position - bar.Length) / grid.FramesPerBeat); ; i++)
        {
            var start = (long)Math.Round(i * grid.FramesPerBeat);
            if (start >= end)
                break;
            var click = i % grid.BeatsPerBar == 0 ? bar : beat;
            for (var at = Math.Max(position, start); at < Math.Min(end, start + click.Length); at++)
            {
                output[(int)(at - position) * 2] += click[at - start];
                output[(int)(at - position) * 2 + 1] += click[at - start];
            }
        }
    }

    private static float[] MakeClick(int sampleRate, double frequency)
    {
        var click = new float[sampleRate / 30];
        for (var i = 0; i < click.Length; i++)
        {
            var time = (double)i / sampleRate;
            click[i] = (float)(0.35 * Math.Sin(2 * Math.PI * frequency * time) * Math.Exp(-time / 0.005));
        }
        return click;
    }
}
