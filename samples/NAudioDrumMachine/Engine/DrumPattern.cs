using System;
using System.Threading;

namespace NAudioDrumMachine.Engine;

/// <summary>One bar of sixteenth notes for each pad. It can be edited while it plays.</summary>
public sealed class DrumPattern
{
    public const int Steps = 16;
    public const int Pads = 16;
    public const byte NormalHit = 90;
    public const byte Accent = 127;

    private readonly byte[] velocities = new byte[Pads * Steps];

    /// <summary>How hard to hit a pad at a step, from 1 to 127. 0 means no hit.</summary>
    public byte this[int pad, int step]
    {
        get => Volatile.Read(ref velocities[Index(pad, step)]);
        set => Volatile.Write(ref velocities[Index(pad, step)], Math.Min(value, (byte)127));
    }

    public void Clear() => Array.Clear(velocities);

    /// <summary>Writes a row, where x is a hit, X is an accent and anything else is a rest.</summary>
    public void SetRow(int pad, string hits)
    {
        for (var step = 0; step < Steps; step++)
        {
            this[pad, step] = (step < hits.Length ? hits[step] : '.') switch
            {
                'x' => NormalHit,
                'X' => Accent,
                _ => 0,
            };
        }
    }

    private static int Index(int pad, int step)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pad);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pad, Pads);
        ArgumentOutOfRangeException.ThrowIfNegative(step);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(step, Steps);
        return pad * Steps + step;
    }
}
