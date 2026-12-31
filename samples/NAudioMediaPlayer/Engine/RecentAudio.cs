using System;
using System.Diagnostics;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// Remembers the last half a second that was played, for showing on the screen. Audio is asked for in blocks, some time
/// before it is heard, so this works out which part is being heard now. It isn't thread safe.
/// </summary>
internal sealed class RecentAudio(int sampleRate)
{
    private readonly float[] ring = new float[sampleRate / 2 * 2];
    private long written;
    private long lastBlock;

    public void Add(float left, float right)
    {
        var index = (int)(written++ % (ring.Length / 2)) * 2;
        ring[index] = left;
        ring[index + 1] = right;
    }

    /// <summary>Adds silence after what was played, and notes the time.</summary>
    public void FinishBlock(int silentFrames)
    {
        for (var i = 0; i < Math.Min(silentFrames, ring.Length / 2); i++)
            Add(0, 0);
        lastBlock = Stopwatch.GetTimestamp();
    }

    /// <summary>Copies what is being heard now, up to the latest frame.</summary>
    /// <param name="stereo">Where to put it. It can hold up to about a quarter of a second.</param>
    /// <param name="latency">The time between a block being asked for and being heard.</param>
    public void Copy(Span<float> stereo, TimeSpan latency) => CopyBefore(stereo, latency - Stopwatch.GetElapsedTime(lastBlock));

    /// <summary>Copies the audio that ends some time before the end of what was added.</summary>
    internal void CopyBefore(Span<float> stereo, TimeSpan before)
    {
        var frames = stereo.Length / 2;
        var capacity = ring.Length / 2;
        var back = Math.Clamp((long)(before.TotalSeconds * sampleRate), 0, capacity - frames);
        var start = written - back - frames;
        for (var i = 0; i < frames; i++)
        {
            var from = start + i;
            var index = from < 0 ? -1 : (int)(from % capacity) * 2;
            stereo[i * 2] = index < 0 ? 0 : ring[index];
            stereo[i * 2 + 1] = index < 0 ? 0 : ring[index + 1];
        }
    }
}
