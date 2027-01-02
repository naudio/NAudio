using System;
using System.Threading;

namespace NAudioDrumMachine.Engine;

/// <summary>Up to sixteen sixteenth notes for each pad. It can be edited while it plays.</summary>
public sealed class DrumPattern
{
    /// <summary>How many steps there is room for.</summary>
    public const int Steps = 16;
    public const int Pads = 16;
    public const byte NormalHit = 90;
    public const byte Accent = 127;

    private readonly byte[] velocities = new byte[Pads * Steps];
    private int length = Steps;

    /// <summary>
    /// How many steps to play before starting again. Making it shorter keeps the hits past the end, so making it longer
    /// again brings them back.
    /// </summary>
    public int Length
    {
        get => Volatile.Read(ref length);
        set => Volatile.Write(ref length, Math.Clamp(value, 1, Steps));
    }

    /// <summary>Whether there is nothing to hear. Hits past the end don't count.</summary>
    public bool IsEmpty
    {
        get
        {
            for (var pad = 0; pad < Pads; pad++)
            {
                if (velocities.AsSpan(pad * Steps, Length).IndexOfAnyExcept((byte)0) >= 0)
                    return false;
            }
            return true;
        }
    }

    /// <summary>How hard to hit a pad at a step, from 1 to 127. 0 means no hit.</summary>
    public byte this[int pad, int step]
    {
        get => Volatile.Read(ref velocities[Index(pad, step)]);
        set => Volatile.Write(ref velocities[Index(pad, step)], Math.Min(value, (byte)127));
    }

    /// <summary>Removes every hit, and keeps the length.</summary>
    public void Clear() => Array.Clear(velocities);

    /// <summary>Writes a row, where x is a hit, X is an accent, o is a soft hit and anything else is a rest.</summary>
    public void SetRow(int pad, string hits)
    {
        for (var step = 0; step < Steps; step++)
        {
            this[pad, step] = (step < hits.Length ? hits[step] : '.') switch
            {
                'x' => NormalHit,
                'X' => Accent,
                'o' => 50,
                _ => 0,
            };
        }
    }

    /// <summary>Copies every step, a pad at a time.</summary>
    public byte[] ToArray() => [.. velocities];

    /// <summary>Replaces every step with ones from <see cref="ToArray"/>.</summary>
    public void Load(ReadOnlySpan<byte> steps)
    {
        if (steps.Length != velocities.Length)
            throw new ArgumentException($"There should be {velocities.Length} steps.", nameof(steps));
        for (var i = 0; i < steps.Length; i++)
            this[i / Steps, i % Steps] = steps[i];
    }

    public void CopyFrom(DrumPattern other)
    {
        Length = other.Length;
        Load(other.ToArray());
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
