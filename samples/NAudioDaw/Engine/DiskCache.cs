using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NAudioDaw.Engine;

/// <summary>
/// Opens the files that a project uses, and loads the parts that are about to be played. Only one
/// thread can use it, but any can render the plans that it makes.
/// </summary>
/// <param name="plugins">Has the project's plug-ins, if there are any.</param>
internal sealed class DiskCache(PluginRack? plugins = null) : IDisposable
{
    private readonly Dictionary<string, AudioSource> sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(AudioSource Source, long Index), long> loaded = [];
    private readonly Dictionary<Guid, TrackState> states = [];
    private readonly Dictionary<Guid, ClipPlan[]> clips = [];
    private readonly Dictionary<Guid, EffectUnit> units = [];
    private readonly Dictionary<Guid, TrackChain> chains = [];
    private MasterSection? master;
    private long lastLoad;

    /// <summary>Opens the files that are new to this project, and closes any that it no longer uses.</summary>
    public RenderPlan MakePlan(Project project, string folder)
    {
        var problems = new List<string>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anySoloed = project.Tracks.Any(t => t.IsSoloed);
        master ??= new MasterSection(project);
        var effects = project.Tracks.Select(t => t.Effects.Select(MakeEffect).ToArray()).ToArray();
        var latencies = effects.Select(track => track.Sum(e => e.Unit.LatencySamples)).ToArray();
        var latency = latencies.DefaultIfEmpty().Max();
        var tracks = project.Tracks.Select(MakeTrack).ToArray();
        foreach (var path in sources.Keys.Except(used, StringComparer.OrdinalIgnoreCase).ToArray())
            Close(path);
        foreach (var id in states.Keys.Except(project.Tracks.Select(t => t.Id)).ToArray())
        {
            states.Remove(id);
            clips.Remove(id);
            chains.Remove(id);
        }
        foreach (var id in units.Keys.Except(effects.SelectMany(e => e).Select(e => e.Id)).ToArray())
            units.Remove(id);
        var shared = master.MakePlan(project);
        return new RenderPlan(tracks, latency + shared.Limiter.Unit.LatencySamples, ToGain(project.MasterDb), shared, new TimeGrid(project), problems);

        EffectPlan MakeEffect(EffectSlot slot)
        {
            var unit = plugins?.Find(slot.Id);
            if (unit == null && !units.TryGetValue(slot.Id, out unit))
                units[slot.Id] = unit = slot.Plugin == null ? EffectCatalog.Make(slot, project.SampleRate) : new EffectUnit(new PassThrough(), [], []);
            return new EffectPlan(slot.Id, unit, EffectCatalog.GetSettings(slot));
        }

        TrackPlan MakeTrack(Track track, int index)
        {
            var gain = (anySoloed ? track.IsSoloed : !track.IsMuted) ? ToGain(track.LevelDb) : 0f;
            var (left, right) = Balance(track.Pan);
            // As with clips, the same chain again means that nothing has changed.
            var running = effects[index].Select(e => e.Unit).ToArray();
            if (!chains.TryGetValue(track.Id, out var chain) || !chain.IsMadeOf(running, latency - latencies[index]))
                chains[track.Id] = chain = new TrackChain(running, latency - latencies[index]);
            if (!states.TryGetValue(track.Id, out var state))
                states[track.Id] = state = new TrackState(track.Id, project.SampleRate, gain * left, gain * right, ToGain(track.ReverbDb), ToGain(track.DelayDb), chain);
            var plans = track.Clips.Select(MakeClip).OfType<ClipPlan>().ToArray();
            // Using the same array again tells the mixer that there is nothing to fade between.
            if (clips.TryGetValue(track.Id, out var before) && before.AsSpan().SequenceEqual(plans))
                plans = before;
            clips[track.Id] = plans;
            return new TrackPlan(state, gain * left, gain * right, ToGain(track.ReverbDb), ToGain(track.DelayDb), plans, effects[index], chain);
        }

        ClipPlan? MakeClip(Clip clip)
        {
            if (failed.Contains(clip.File))
                return null;
            AudioSource? source;
            try
            {
                var path = Path.GetFullPath(clip.File, folder);
                used.Add(path);
                if (!sources.TryGetValue(path, out source))
                    sources[path] = source = new AudioSource(path, project.SampleRate);
            }
            catch (Exception ex)
            {
                // The file could have been replaced by anything. The rest should still play.
                failed.Add(clip.File);
                problems.Add($"{Path.GetFileName(clip.File)}: {ex.Message}");
                return null;
            }
            return new ClipPlan(source, clip.Start, clip.Offset, clip.Length, ToGain(clip.GainDb), clip.FadeIn, clip.FadeOut);
        }
    }

    /// <summary>Loads what is needed to play from one position to another, starting with what is needed soonest.</summary>
    /// <param name="plan">The latest plan that this made.</param>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last.</param>
    /// <param name="shouldStop">Asked after each block. There is something more urgent to do if it is true.</param>
    /// <returns>False if it stopped early.</returns>
    public bool Load(RenderPlan plan, long from, long to, Func<bool>? shouldStop = null)
    {
        var now = lastLoad = Environment.TickCount64;
        var needed = new List<(long Time, AudioSource Source, long Index)>();
        foreach (var clip in plan.Tracks.SelectMany(t => t.Clips))
        {
            var toFile = clip.Offset - clip.Start;
            var first = Math.Max(from, clip.Start) + toFile;
            var last = Math.Min(Math.Min(to, clip.Start + clip.Length) + toFile, clip.Source.Frames) - 1;
            if (first > last)
                continue;
            for (var index = first / AudioSource.BlockFrames; index <= last / AudioSource.BlockFrames; index++)
            {
                if (clip.Source.GetBlock(index) == null)
                    needed.Add((index * AudioSource.BlockFrames - toFile, clip.Source, index));
                else
                    loaded[(clip.Source, index)] = now;
            }
        }
        foreach (var (_, source, index) in needed.OrderBy(n => n.Time))
        {
            // Two clips can need the same block.
            if (source.GetBlock(index) != null)
                continue;
            source.Load(index);
            loaded[(source, index)] = now;
            if (shouldStop?.Invoke() == true)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Drops the blocks that hadn't been needed for a while at the last <see cref="Load"/>. How long
    /// that took doesn't count, or a slow disk would lose what it had just loaded.
    /// </summary>
    public void Trim(int milliseconds)
    {
        var oldest = lastLoad - milliseconds;
        foreach (var (block, _) in loaded.Where(b => b.Value < oldest).ToArray())
        {
            block.Source.Drop(block.Index);
            loaded.Remove(block);
        }
    }

    public void Dispose()
    {
        foreach (var path in sources.Keys.ToArray())
            Close(path);
    }

    internal static float ToGain(float decibels) => decibels <= Project.SilentDb ? 0f : MathF.Pow(10f, MathF.Min(decibels, Project.HighestLevelDb) / 20f);

    private void Close(string path)
    {
        sources.Remove(path, out var source);
        source!.Dispose();
        foreach (var block in loaded.Keys.Where(b => b.Source == source).ToArray())
            loaded.Remove(block);
    }

    /// <summary>Turns down the far side only, so a track in the centre isn't changed at all.</summary>
    private static (float Left, float Right) Balance(float pan)
    {
        if (pan == 0f)
            return (1f, 1f);
        var angle = (Math.Clamp(pan, -1f, 1f) + 1f) * MathF.PI / 4f;
        return (MathF.Min(1f, MathF.Sqrt(2f) * MathF.Cos(angle)), MathF.Min(1f, MathF.Sqrt(2f) * MathF.Sin(angle)));
    }
}
