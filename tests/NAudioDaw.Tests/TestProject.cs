using System;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

/// <summary>Short ways to set up a mix.</summary>
internal static class TestEdits
{
    public static Project SwitchLimiter(this Project project, bool isOn) => project.ChangeEffect(project.Limiter.Id, e => e with { IsOn = isOn });
}

/// <summary>Checks that the audio thread doesn't allocate.</summary>
internal static class Allocations
{
    private const int MaxRuns = 3;

    /// <summary>
    /// Passes as soon as a run allocates nothing. The runtime can allocate a little on this thread the
    /// first time it runs some code, or when it recompiles it, and no warm-up is sure to get that out of
    /// the way. Each run must start again with a new player, so that anything the engine itself allocates
    /// shows up in all of them, even if it only does so once for each player.
    /// </summary>
    /// <param name="run">Does everything from the start, and returns the bytes allocated.</param>
    public static void AssertNone(Func<long> run)
    {
        var allocated = new long[MaxRuns];
        for (var i = 0; i < MaxRuns; i++)
        {
            allocated[i] = run();
            if (allocated[i] == 0)
                return;
        }
        Assert.Fail($"Every run allocated: {string.Join(", ", allocated)} bytes");
    }
}

/// <summary>A project folder that is deleted afterwards, and audio to put in it.</summary>
internal sealed class TestProject : IDisposable
{
    public const int Rate = 48000;

    public string Folder { get; } = Directory.CreateTempSubdirectory("daw").FullName;

    public string Path(string name) => System.IO.Path.Combine(Folder, name);

    /// <summary>Writes a float WAV file, and gives its samples back interleaved.</summary>
    public float[] WriteWav(string name, int frames, int channels = 1, int rate = Rate, Func<int, int, float>? sample = null)
    {
        // Not the hash code of the name, which is different each time the tests run.
        var random = new Random(name.Sum(c => c) ^ frames);
        var samples = new float[frames * channels];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = sample?.Invoke(i / channels, i % channels) ?? random.NextSingle() * 0.5f - 0.25f;
        using var writer = new WaveFileWriter(Path(name), WaveFormat.CreateIeeeFloatWaveFormat(rate, channels));
        writer.WriteSamples(samples, 0, samples.Length);
        return samples;
    }

    /// <summary>Mixes part of a project without a player, lined up with the timeline.</summary>
    public float[] Render(Project project, long from = 0, int? frames = null)
    {
        var length = frames ?? (int)(project.Length - from);
        return RenderLate(project, from, length, out _);
    }

    /// <summary>What a player plays from a position, which is late by the latency of the effects.</summary>
    /// <param name="project">The project.</param>
    /// <param name="from">The position.</param>
    /// <param name="frames">How much to play.</param>
    /// <param name="isStarting">Whether it was silent before.</param>
    public float[] RenderHeard(Project project, long from, int frames, bool isStarting)
    {
        RenderLate(project, from, 0, out var latency);
        return isStarting
            ? [.. new float[latency * 2], .. Render(project, from, frames - latency)]
            : Render(project, from - latency, frames);
    }

    private float[] RenderLate(Project project, long from, int length, out int latency)
    {
        using var cache = new DiskCache();
        var plan = cache.MakePlan(project, Folder);
        var mixer = new Mixer(project.SampleRate);
        latency = plan.Latency;
        var output = new float[(length + latency) * 2];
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
        return output[(latency * 2)..];
    }

    public void Dispose() => Directory.Delete(Folder, true);
}
