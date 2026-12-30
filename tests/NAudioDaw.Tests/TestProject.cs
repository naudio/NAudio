using System;
using System.IO;
using NAudio.Wave;
using NAudioDaw.Engine;

namespace NAudioDaw.Tests;

/// <summary>A project folder that is deleted afterwards, and audio to put in it.</summary>
internal sealed class TestProject : IDisposable
{
    public const int Rate = 48000;

    public string Folder { get; } = Directory.CreateTempSubdirectory("daw").FullName;

    public string Path(string name) => System.IO.Path.Combine(Folder, name);

    /// <summary>Writes a float WAV file, and gives its samples back interleaved.</summary>
    public float[] WriteWav(string name, int frames, int channels = 1, int rate = Rate, Func<int, int, float>? sample = null)
    {
        var random = new Random(name.GetHashCode(StringComparison.Ordinal) ^ frames);
        var samples = new float[frames * channels];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = sample?.Invoke(i / channels, i % channels) ?? random.NextSingle() * 0.5f - 0.25f;
        using var writer = new WaveFileWriter(Path(name), WaveFormat.CreateIeeeFloatWaveFormat(rate, channels));
        writer.WriteSamples(samples, 0, samples.Length);
        return samples;
    }

    /// <summary>Mixes part of a project without a player.</summary>
    public float[] Render(Project project, long from = 0, int? frames = null)
    {
        using var cache = new DiskCache();
        var plan = cache.MakePlan(project, Folder);
        var mixer = new Mixer(project.SampleRate);
        var output = new float[(frames ?? (int)(project.Length - from)) * 2];
        var voice = new Voice(plan, from, true);
        for (var done = 0; done < output.Length;)
        {
            var count = Math.Min(Mixer.MaxFrames, (output.Length - done) / 2);
            cache.Load(plan, voice.Position, voice.Position + count);
            if (!mixer.Render(output.AsSpan(done, count * 2), voice, default, mixer.FadeFrames))
                throw new InvalidOperationException("Audio was missing.");
            voice = voice.Advance(count);
            done += count * 2;
        }
        return output;
    }

    public void Dispose() => Directory.Delete(Folder, true);
}
