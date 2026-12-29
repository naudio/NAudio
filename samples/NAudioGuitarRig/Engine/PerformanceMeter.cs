using System.Diagnostics;
using System.Threading;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// Times the audio callback. Load is processing time as a fraction of the time available;
/// a callback that takes longer than that, or arrives far too late, risks a dropout.
/// </summary>
public sealed class PerformanceMeter
{
    private readonly bool checkArrival;
    private long started;
    private long previousStart;
    private long busyTicks;
    private long availableTicks;
    private double worst;
    private int late;

    /// <param name="checkArrival">
    /// Whether callbacks should arrive at a steady rate, as a driver's do. File playback
    /// fills its buffer in bursts, so there only processing time is meaningful.
    /// </param>
    public PerformanceMeter(bool checkArrival)
    {
        this.checkArrival = checkArrival;
    }

    /// <summary>Callbacks that overran or came late since the start.</summary>
    public int LateCallbacks => Volatile.Read(ref late);

    public void Begin() => started = Stopwatch.GetTimestamp();

    public void End(int frames, int sampleRate)
    {
        var available = (long)(Stopwatch.Frequency * (double)frames / sampleRate);
        var busy = Stopwatch.GetTimestamp() - started;
        var gap = previousStart == 0 ? 0 : started - previousStart;
        previousStart = started;
        // Two buffers' grace: drivers with internal buffering call back unevenly.
        if (busy > available || (checkArrival && gap > 3 * available))
            Interlocked.Increment(ref late);
        Interlocked.Add(ref busyTicks, busy);
        Interlocked.Add(ref availableTicks, available);
        var load = (double)busy / available;
        if (load > Volatile.Read(ref worst))
            Volatile.Write(ref worst, load);
    }

    /// <summary>The average and worst load since the last call.</summary>
    public (double Average, double Worst) TakeLoad()
    {
        var busy = Interlocked.Exchange(ref busyTicks, 0);
        var available = Interlocked.Exchange(ref availableTicks, 0);
        var peak = Interlocked.Exchange(ref worst, 0);
        return (available == 0 ? 0 : (double)busy / available, peak);
    }
}
