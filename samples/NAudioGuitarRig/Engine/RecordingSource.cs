using System;
using System.IO;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// Loops a dry guitar recording through a <see cref="RigChain"/>, as a source that any
/// NAudio player can play.
/// </summary>
public sealed class RecordingSource : ISampleProvider
{
    private readonly RigChain chain;
    private readonly float[] recording;
    private readonly float[] block = new float[RigChain.BlockFrames];
    private int position;

    public RecordingSource(RigChain chain, float[] recording, int sampleRate)
    {
        if (recording.Length == 0)
            throw new InvalidDataException("The recording is empty.");
        this.chain = chain;
        this.recording = recording;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
    }

    public WaveFormat WaveFormat { get; }

    public PerformanceMeter Meter { get; } = new(checkArrival: false);

    public int Read(Span<float> buffer)
    {
        var total = buffer.Length / 2 * 2;
        var remaining = buffer[..total];
        while (!remaining.IsEmpty)
        {
            var frames = Math.Min(block.Length, remaining.Length / 2);
            for (var i = 0; i < frames; i++)
            {
                block[i] = recording[position];
                position = position + 1 == recording.Length ? 0 : position + 1;
            }
            Meter.Begin();
            chain.Process(block.AsSpan(0, frames), remaining[..(frames * 2)]);
            Meter.End(frames, WaveFormat.SampleRate);
            remaining = remaining[(frames * 2)..];
        }
        return total;
    }

    /// <summary>Reads a WAV file's first channel, where a guitar is normally recorded.</summary>
    public static (float[] Samples, int SampleRate) LoadWav(string path)
    {
        using var reader = new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        var channels = provider.WaveFormat.Channels;
        var samples = new float[reader.SampleCount];
        var buffer = new float[4096 * channels];
        var count = 0;
        int read;
        while (count < samples.Length && (read = provider.Read(buffer)) > 0)
        {
            for (var i = 0; i + channels <= read && count < samples.Length; i += channels)
                samples[count++] = buffer[i];
        }
        return (samples[..count], provider.WaveFormat.SampleRate);
    }
}
