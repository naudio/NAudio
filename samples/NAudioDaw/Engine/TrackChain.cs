using System;

namespace NAudioDaw.Engine;

/// <summary>
/// The effects on a track, in order. It then waits for as long as it takes to keep in time with the
/// track whose effects take longest. A change to either makes a new one, though it can share effects.
/// </summary>
internal sealed class TrackChain(EffectUnit[] units, int delay)
{
    private readonly float[] waiting = new float[delay * 2];
    private int at;

    public bool IsMadeOf(ReadOnlySpan<EffectUnit> others, int otherDelay) => delay == otherDelay && others.SequenceEqual(units);

    /// <summary>Clears everything that is on its way through.</summary>
    public void Reset()
    {
        foreach (var unit in units)
            unit.Reset();
        Array.Clear(waiting);
    }

    /// <param name="mix">The sound.</param>
    /// <param name="voice">Where it is on the timeline.</param>
    /// <param name="offset">How far into the block it starts.</param>
    public void Process(Span<float> mix, in Voice voice, int offset)
    {
        var position = voice.Position + (voice.IsPlaying ? offset : 0);
        foreach (var unit in units)
        {
            unit.SetTransport(position, voice.IsPlaying, voice.Plan!.Grid);
            unit.Process(mix);
            // It comes out late, so the next one is still on an earlier part.
            position -= unit.LatencySamples;
        }
        if (delay == 0)
            return;
        foreach (ref var sample in mix)
        {
            (sample, waiting[at]) = (waiting[at], sample);
            at = at + 1 == waiting.Length ? 0 : at + 1;
        }
    }
}
