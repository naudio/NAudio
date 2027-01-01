using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

/// <summary>Makes files to play in a folder of its own, and reads what a player plays. Nothing is heard.</summary>
internal sealed class TestAudio : IDisposable
{
    public const int Rate = 44100;

    /// <summary>Where the sweep in the test files is cut in two, and where it ends.</summary>
    public const int SweepSplit = 20123;
    public const int SweepEnd = 40000;

    public string Folder { get; } = Directory.CreateTempSubdirectory("NAudioMediaPlayer").FullName;

    public static string TestFile(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "TestFiles", name);

    public static float Sweep(int frame)
    {
        var t = (double)frame / Rate;
        return (float)(0.5 * Math.Sin(2 * Math.PI * (200 * t + 400 * t * t)));
    }

    /// <summary>Saves a stereo float WAV file with the same signal on both sides.</summary>
    public Track MakeTrack(string name, int frames, Func<int, float> signal, int rate = Rate)
    {
        var path = Path.GetFullPath(name, Folder);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(rate, 2));
        for (var i = 0; i < frames; i++)
        {
            writer.WriteSample(signal(i));
            writer.WriteSample(signal(i));
        }
        return new Track(path);
    }

    /// <summary>Plays some frames, and returns the left channel.</summary>
    public static float[] Play(Player player, int frames, int block = 480)
    {
        var left = new List<float>(frames);
        var buffer = new float[block * 2];
        while (left.Count < frames)
        {
            var count = Math.Min(block, frames - left.Count);
            Assert.That(player.WaitUntilReady(count), "decoding took too long");
            player.Read(buffer.AsSpan(0, count * 2));
            for (var i = 0; i < count; i++)
                left.Add(buffer[i * 2]);
        }
        return [.. left];
    }

    /// <summary>Reads the left channel of a whole file.</summary>
    public static float[] ReadAll(TrackReader reader)
    {
        var left = new List<float>();
        var buffer = new float[2000];
        int read;
        while ((read = reader.Read(buffer)) > 0)
        {
            for (var i = 0; i < read; i += 2)
                left.Add(buffer[i]);
        }
        return [.. left];
    }

    /// <summary>The typical size of the difference between some audio and what it should be.</summary>
    public static double Difference(ReadOnlySpan<float> actual, Func<int, float> expected)
    {
        double total = 0;
        for (var i = 0; i < actual.Length; i++)
            total += Math.Pow(actual[i] - expected(i), 2);
        return Math.Sqrt(total / actual.Length);
    }

    public void Dispose() => Directory.Delete(Folder, true);
}
