using System;
using NAudio.Sequencing;

namespace NAudioDrumMachine.Engine;

/// <summary>
/// Works out which sample each step starts on. It keeps its place and only ever moves on to
/// the next step, so changing the tempo or swing while it runs can't skip a step or repeat one.
/// </summary>
public sealed class StepClock
{
    private static readonly double TicksPerStep = MusicalTime.TicksPerDivision(16);

    private double position;
    private long nextStep;

    /// <summary>In beats (quarter notes) per minute.</summary>
    public double Tempo { get; set; } = 120;

    /// <summary>How far to delay every second step, as a share of a step: 0 is straight, and a third is a triplet feel.</summary>
    public double Swing { get; set; }

    public void Restart()
    {
        position = 0;
        nextStep = 0;
    }

    /// <summary>Finds the next step if it starts within this many frames. Otherwise, moves past them.</summary>
    /// <param name="frames">How many frames are left to fill.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="offset">How many frames there are before the step, all of which are now used up.</param>
    /// <param name="step">Which step it is, counting up for ever.</param>
    public bool TryAdvance(int frames, int sampleRate, out int offset, out long step)
    {
        var ticksPerFrame = Tempo / 60 * MusicalTime.CanonicalPpq / sampleRate;
        var delay = (nextStep & 1) == 0 ? 0 : Swing;
        // The tiny allowance stops rounding errors from pushing a step one sample late.
        var wait = Math.Max(0, Math.Ceiling(((nextStep + delay) * TicksPerStep - position) / ticksPerFrame - 1e-6));
        step = nextStep;
        if (wait >= frames)
        {
            offset = frames;
            position += frames * ticksPerFrame;
            return false;
        }
        offset = (int)wait;
        position += offset * ticksPerFrame;
        nextStep++;
        return true;
    }
}
