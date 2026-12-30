using System;
using System.IO;
using NAudio.Dsp;
using NAudio.Wave;

namespace NAudioDrumMachine.Engine;

/// <summary>A sound that a pad can play, held in memory. It never changes, so any thread can use it.</summary>
public sealed class DrumSound
{
    private const int MaxSeconds = 60;
    private const int FadeFrames = 64;

    private DrumSound(string name, SampleSource left, SampleSource? right, string? path)
    {
        Name = name;
        Left = left;
        Right = right;
        Path = path;
    }

    public string Name { get; }

    public SampleSource Left { get; }

    /// <summary>The right channel, or null if the sound is mono.</summary>
    public SampleSource? Right { get; }

    /// <summary>The file it was loaded from, or null if it is built in.</summary>
    public string? Path { get; }

    public int SampleRate => Left.SampleRate;

    public int Frames => Left.Data.Length;

    public double Seconds => (double)Frames / SampleRate;

    public static DrumSound FromSamples(string name, int sampleRate, float[] left, float[]? right = null, string? path = null)
    {
        if (left.Length == 0)
            throw new InvalidDataException("There is no audio in this file.");
        return new DrumSound(name, MakeSource(left, sampleRate), right == null ? null : MakeSource(right, sampleRate), path);
    }

    /// <summary>Reads any file that <see cref="AudioFileReader"/> can. Channels after the second are left out.</summary>
    public static DrumSound Load(string path)
    {
        using var reader = new AudioFileReader(path);
        var format = reader.WaveFormat;
        var buffer = new float[4096 * format.Channels];
        var left = new float[format.SampleRate];
        var isStereo = format.Channels > 1;
        var right = isStereo ? new float[format.SampleRate] : [];
        var frames = 0;
        int read;
        while ((read = reader.Read(buffer.AsSpan()) / format.Channels) > 0)
        {
            if (frames + read > MaxSeconds * format.SampleRate)
                throw new InvalidDataException($"Sounds can be up to {MaxSeconds} seconds long.");
            if (frames + read > left.Length)
            {
                Array.Resize(ref left, left.Length * 2);
                if (isStereo)
                    Array.Resize(ref right, left.Length);
            }
            for (var i = 0; i < read; i++, frames++)
            {
                left[frames] = buffer[i * format.Channels];
                if (isStereo)
                    right[frames] = buffer[i * format.Channels + 1];
            }
        }
        return FromSamples(System.IO.Path.GetFileNameWithoutExtension(path), format.SampleRate, left[..frames], isStereo ? right[..frames] : null, path);
    }

    private static SampleSource MakeSource(float[] data, int sampleRate)
    {
        // Recordings are often cut off before they are silent, which would click.
        var fade = Math.Min(FadeFrames, data.Length);
        for (var i = 0; i < fade; i++)
            data[^(i + 1)] *= (float)i / fade;
        return new SampleSource(data, sampleRate);
    }
}
