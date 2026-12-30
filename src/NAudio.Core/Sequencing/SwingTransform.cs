using System;

namespace NAudio.Sequencing;

/// <summary>
/// A snap-based swing transform: events that sit exactly on an odd grid line are delayed by
/// a fraction of the grid step. Events not aligned to the grid are passed through unchanged
/// (this matches how musicians think of swing applied to a quantised drum pattern).
/// </summary>
public sealed class SwingTransform : IPositionTransform
{
    // How close to the edge of a delayed event's wait counts as inside it, to allow for rounding
    // between ticks and frames.
    private const long MarginTicks = 2;

    private double amount;
    private long gridTicks;

    // What the events are being played with, which can briefly lag behind the properties. Only
    // the thread that runs the queries uses these once there has been one.
    private double activeAmount;
    private long activeGridTicks; // 0 until the first query

    /// <summary>Creates a swing transform with the given grid (typically a 16th note) and amount.</summary>
    public SwingTransform(long gridTicks, double amount = 0.0)
    {
        GridTicks = gridTicks;
        Amount = amount;
    }

    /// <summary>
    /// The fraction of the grid step by which odd grid events are delayed. 0 = straight; 0.5 =
    /// halfway to the next grid line (a 32nd offset if the grid is 16ths); ~0.333 ≈ triplet feel.
    /// Negative values are clamped to 0 — leading swing is not supported in v1.
    /// </summary>
    /// <remarks>
    /// This can be changed during playback. <see cref="EventBufferQuery"/> waits until no delayed
    /// event could be pending before it uses the new value, which takes less than a grid step, so
    /// that the change can't skip an event or play it twice.
    /// </remarks>
    public double Amount
    {
        get => amount;
        set
        {
            if (value < 0) value = 0;
            if (value > 0.95) value = 0.95;
            amount = value;
        }
    }

    /// <summary>The grid resolution in canonical ticks (typically <see cref="MusicalTime.TicksPerDivision(int)"/> with division=16).</summary>
    /// <remarks>During playback, a change waits in the same way as one to <see cref="Amount"/>.</remarks>
    public long GridTicks
    {
        get => gridTicks;
        set
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "Grid must be positive.");
            gridTicks = value;
        }
    }

    private (double Amount, long GridTicks) Current => activeGridTicks == 0 ? (amount, gridTicks) : (activeAmount, activeGridTicks);

    /// <summary>
    /// Starts using the latest settings, unless playback is at a point where a delayed event may
    /// be waiting to play or have just played. Moving an event then could put it on the wrong
    /// side of the playback position, and so miss it or repeat it.
    /// </summary>
    internal void ApplyChanges(long tick, LoopRegion? loop)
    {
        var (newAmount, newGrid) = (amount, gridTicks);
        if (newAmount == activeAmount && newGrid == activeGridTicks)
            return;
        if (activeGridTicks != 0 && (MayMoveEvents(activeAmount, activeGridTicks) || MayMoveEvents(newAmount, newGrid)))
            return;
        activeAmount = newAmount;
        activeGridTicks = newGrid;

        bool MayMoveEvents(double swing, long grid)
        {
            if (loop is not { } region || tick < region.EndTick)
                return IsInDelay(tick, swing, grid);
            // Events are swung by where they are in the loop. The last pass may not have finished:
            // an event near the end of it can be delayed into this one.
            var position = region.StartTick + (tick - region.StartTick) % region.LengthTicks;
            return IsInDelay(position, swing, grid) || IsInDelay(position + region.LengthTicks, swing, grid);
        }
    }

    /// <summary>Whether a tick is between an odd grid line and where swing moves it to.</summary>
    private static bool IsInDelay(long tick, double swing, long grid)
    {
        var sinceOddLine = tick % (2 * grid) - grid;
        return sinceOddLine > -MarginTicks && sinceOddLine < swing * grid + MarginTicks;
    }

    /// <inheritdoc/>
    public long Transform(long nominalTick)
    {
        var (localAmount, localGrid) = Current;
        var rem = nominalTick % localGrid;
        if (rem != 0) return nominalTick;
        var gridPos = nominalTick / localGrid;
        if ((gridPos & 1L) == 0) return nominalTick;
        return nominalTick + (long)(localAmount * localGrid);
    }

    /// <inheritdoc/>
    public long MaxShiftTicks
    {
        get
        {
            var (localAmount, localGrid) = Current;
            return (long)(localAmount * localGrid) + 1;
        }
    }
}
