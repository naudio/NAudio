using System.Threading;

namespace NAudioDaw.Engine;

/// <summary>Remembers the highest level from the audio thread until the window next asks for it.</summary>
internal sealed class PeakMeter
{
    private float peak;

    public void Add(float level)
    {
        if (level > Volatile.Read(ref peak))
            Volatile.Write(ref peak, level);
    }

    /// <summary>The highest level since this was last called.</summary>
    public float Take() => Interlocked.Exchange(ref peak, 0f);
}
