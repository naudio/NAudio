using System;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>Saves the mix as a WAV file, faster than real time.</summary>
public static class ProjectExporter
{
    private const int BitsPerSample = 24;

    /// <summary>Plug-ins can't be relied on to say how long they ring for, so it goes on until a second of near silence.</summary>
    private const float QuietPeak = 0.0003f; // -70 dB

    /// <summary>Some never fall silent, such as those that add tape hiss.</summary>
    private const int LongestPluginTailSeconds = 15;

    /// <param name="project">What to export.</param>
    /// <param name="folder">The project's folder.</param>
    /// <param name="path">Where to save the mix.</param>
    /// <param name="progress">Told how far it has got, from 0 to 1.</param>
    /// <param name="cancellation">Stops it, and deletes what there is of the file.</param>
    /// <param name="plugins">Has the project's plug-ins. A player can't be using them at the same time.</param>
    /// <returns>The highest level in the mix, in dB. Anything over 0 has been clipped.</returns>
    /// <exception cref="InvalidOperationException">The project is empty, or some of its files can't be read.</exception>
    public static float Export(Project project, string folder, string path, IProgress<double>? progress = null, CancellationToken cancellation = default, PluginRack? plugins = null)
    {
        var length = project.Length;
        if (length == 0)
            throw new InvalidOperationException("There is nothing to export yet.");
        using var cache = new DiskCache(plugins);
        var plan = cache.MakePlan(project, folder);
        ThrowIfAnyProblems(plan);

        var mixer = new Mixer(project.SampleRate);
        var voice = new Voice(plan, 0, true);
        // The mix comes out late, so the beginning is left out and it goes on for longer.
        var skip = plan.Latency;
        length += EffectCatalog.GetTail(project);
        var end = length + skip;
        var limit = project.Tracks.Any(t => t.Effects.Any(e => e.Plugin != null && e.IsOn)) ? end + LongestPluginTailSeconds * project.SampleRate : end;
        var quiet = 0;
        var buffer = new float[Mixer.MaxFrames * 2];
        var peak = 0f;
        // This can't overwrite one of the project's own files, as they are all open.
        var writer = new WaveFileWriter(path, new WaveFormat(project.SampleRate, BitsPerSample, 2));
        try
        {
            using (writer)
            {
                while (voice.Position < end || (voice.Position < limit && quiet < project.SampleRate))
                {
                    cancellation.ThrowIfCancellationRequested();
                    var frames = (int)Math.Min(Mixer.MaxFrames, (voice.Position < end ? end : limit) - voice.Position);
                    cache.Load(plan, voice.Position, voice.Position + frames);
                    var mix = buffer.AsSpan(0, frames * 2);
                    mixer.Render(mix, voice, default, mixer.FadeFrames);
                    var wanted = mix[(Math.Min(frames, skip) * 2)..];
                    skip -= Math.Min(frames, skip);
                    var blockPeak = 0f;
                    foreach (var sample in wanted)
                        blockPeak = MathF.Max(blockPeak, MathF.Abs(sample));
                    peak = MathF.Max(peak, blockPeak);
                    quiet = blockPeak < QuietPeak ? quiet + frames : 0;
                    // This clips anything too loud.
                    writer.WriteSamples(buffer, mix.Length - wanted.Length, wanted.Length);
                    voice = voice.Advance(frames);
                    cache.Trim(0);
                    progress?.Report(Math.Min(1, (double)voice.Position / end));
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
