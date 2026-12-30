using System;
using System.Threading;

namespace NAudioDaw.Engine;

/// <summary>Which inputs a track listens to. They are the same for a mono track.</summary>
public sealed record InputRoute(Guid Track, int Left, int Right, bool IsMonitored);

/// <summary>Which part of a buffer the transport was running for, and where it was on the timeline.</summary>
public readonly record struct RunningPart(int Offset, int Frames, long Position);

/// <summary>
/// Plays a project and handles the inputs at the same time, for a device that does both together. The
/// device fills <see cref="Inputs"/> and then calls <see cref="Process"/>, on its own thread.
/// </summary>
public sealed class LiveAudio
{
    private readonly ProjectPlayer player;
    private readonly float[] peaks;
    private volatile InputRoute[] routes = [];
    private volatile Recorder? recorder;

    public LiveAudio(ProjectPlayer player, int inputChannels, int maxFrames)
    {
        this.player = player;
        peaks = new float[inputChannels];
        Inputs = new float[inputChannels][];
        for (var i = 0; i < inputChannels; i++)
            Inputs[i] = new float[maxFrames];
    }

    /// <summary>A buffer for each input.</summary>
    public float[][] Inputs { get; }

    /// <summary>The inputs must exist. A new array has to be set to change anything.</summary>
    public InputRoute[] Routes
    {
        get => routes;
        set => routes = value;
    }

    /// <summary>Records while the transport is running. Set it before starting.</summary>
    public Recorder? Recorder
    {
        get => recorder;
        set => recorder = value;
    }

    /// <summary>Makes the next buffer of output, in stereo.</summary>
    public void Process(Span<float> output)
    {
        var frames = output.Length / 2;
        for (var channel = 0; channel < peaks.Length; channel++)
        {
            var peak = Volatile.Read(ref peaks[channel]);
            foreach (var sample in Inputs[channel].AsSpan(0, frames))
                peak = MathF.Max(peak, MathF.Abs(sample));
            Volatile.Write(ref peaks[channel], peak);
        }
        player.Read(output, this, out var running);
        if (running.Frames > 0)
            recorder?.Write(Inputs, running);
    }

    /// <summary>The highest level of an input since this was last called.</summary>
    public float TakePeak(int channel) => Interlocked.Exchange(ref peaks[channel], 0f);

    /// <summary>Adds a track's input to its clips, ahead of its level and pan.</summary>
    internal void AddMonitor(Span<float> mix, TrackState track, int offset)
    {
        InputRoute? route = null;
        foreach (var candidate in routes)
        {
            if (candidate.Track == track.Id)
                route = candidate;
        }
        if (route == null)
            return;
        track.Monitor.SetTarget(route.IsMonitored ? 1f : 0f);
        if (!route.IsMonitored && track.Monitor.IsSettled)
            return;
        var (left, right) = (Inputs[route.Left], Inputs[route.Right]);
        for (var i = 0; i < mix.Length / 2; i++)
        {
            var gain = track.Monitor.Process();
            mix[i * 2] += left[offset + i] * gain;
            mix[i * 2 + 1] += right[offset + i] * gain;
        }
    }
}
