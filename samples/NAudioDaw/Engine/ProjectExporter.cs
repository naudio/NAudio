using System;
using System.IO;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>Saves the mix as a WAV file, faster than real time.</summary>
public static class ProjectExporter
{
    private const int BitsPerSample = 24;

    /// <returns>The highest level in the mix, in dB. Anything over 0 has been clipped.</returns>
    /// <exception cref="InvalidOperationException">The project is empty, or some of its files can't be read.</exception>
    public static float Export(Project project, string folder, string path, IProgress<double>? progress = null, CancellationToken cancellation = default)
    {
        var length = project.Length;
        if (length == 0)
            throw new InvalidOperationException("There is nothing to export yet.");
        using var cache = new DiskCache();
        var plan = cache.MakePlan(project, folder);
        ThrowIfAnyProblems(plan);

        var mixer = new Mixer(project.SampleRate);
        var voice = new Voice(plan, 0, true);
        // The mix comes out late, so the beginning is left out and it goes on for longer.
        var skip = plan.Latency;
        length += EffectCatalog.GetTail(project);
        var end = length + skip;
        var buffer = new float[Mixer.MaxFrames * 2];
        var peak = 0f;
        // This can't overwrite one of the project's own files, as they are all open.
        var writer = new WaveFileWriter(path, new WaveFormat(project.SampleRate, BitsPerSample, 2));
        try
        {
            using (writer)
            {
                while (voice.Position < end)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var frames = (int)Math.Min(Mixer.MaxFrames, end - voice.Position);
                    cache.Load(plan, voice.Position, voice.Position + frames);
                    var mix = buffer.AsSpan(0, frames * 2);
                    mixer.Render(mix, voice, default, mixer.FadeFrames);
                    var wanted = mix[(Math.Min(frames, skip) * 2)..];
                    skip -= Math.Min(frames, skip);
                    foreach (var sample in wanted)
                        peak = MathF.Max(peak, MathF.Abs(sample));
                    // This clips anything too loud.
                    writer.WriteSamples(buffer, mix.Length - wanted.Length, wanted.Length);
                    voice = voice.Advance(frames);
                    cache.Trim(0);
                    progress?.Report((double)voice.Position / end);
                }
            }
            ThrowIfAnyProblems(plan);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        return 20f * MathF.Log10(MathF.Max(peak, 1e-6f));
    }

    private static void ThrowIfAnyProblems(RenderPlan plan)
    {
        if (plan.FindProblems() is { Count: > 0 } problems)
            throw new InvalidOperationException($"Some files can't be read. {string.Join(" ", problems)}");
    }
}
