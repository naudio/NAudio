using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;

namespace NAudioDaw.Engine;

/// <summary>Which plug-in an effect is. Projects don't say where it is installed, so that opening one can't run any other file.</summary>
/// <param name="Module">The name of its file or folder.</param>
/// <param name="ClassId">Which of the plug-ins in the file.</param>
/// <param name="Name">What to call it.</param>
/// <param name="Vendor">Who made it.</param>
public sealed record PluginInfo(string Module, string ClassId, string Name, string Vendor);

/// <summary>
/// A plug-in that is running. Only <see cref="IAudioEffect.Process"/> and <see cref="SetTransport"/>
/// are called on the audio thread, and everything else is on the thread that made it.
/// </summary>
public interface IPluginEffect : IAudioEffect, IDisposable
{
    /// <summary>Something has been changed in the plug-in's own window.</summary>
    event Action? Changed;

    /// <summary>It now takes a different time to process the sound.</summary>
    event Action? LatencyChanged;

    /// <summary>Why it has stopped working, or null if it hasn't.</summary>
    string? Problem { get; }

    /// <summary>Says where the next block is on the timeline.</summary>
    void SetTransport(long position, bool isPlaying, TimeGrid grid);

    /// <summary>Gets all of its settings, as text.</summary>
    string Save();

    /// <summary>Goes back to some that it saved. It can be playing.</summary>
    void Load(string state);
}

/// <summary>
/// The plug-ins that a project is using. They can only be made and changed on the thread that has their
/// windows, so they are kept here instead of with the other effects. They stay until the project
/// closes, as undoing an edit can bring any of them back.
/// </summary>
/// <param name="sampleRate">The project's.</param>
/// <param name="open">Makes a plug-in, or throws an exception that says why it can't.</param>
public sealed class PluginRack(int sampleRate, Func<PluginInfo, IPluginEffect> open) : IDisposable
{
    /// <summary>Some plug-ins go on saying that they have changed for a moment after they are given their settings.</summary>
    private const int SettleMilliseconds = 500;

    private readonly Dictionary<Guid, Entry> entries = [];
    private readonly ConcurrentDictionary<Guid, EffectUnit> units = new(); // the disk thread reads this one
    private readonly HashSet<Guid> failed = [];
    private readonly HashSet<IPluginEffect> reported = [];

    /// <summary>A setting has been changed in a plug-in's window. It is raised many times as a knob turns.</summary>
    public event Action? Changed;

    /// <summary>The player has to work out the timing of the mix again.</summary>
    public event Action? LatencyChanged;

    /// <summary>Makes a plug-in for an effect that is about to be added.</summary>
    /// <returns>The effect, with the plug-in's first settings.</returns>
    public EffectSlot Add(PluginInfo info)
    {
        var slot = new EffectSlot(EffectCatalog.Plugin) { Plugin = info };
        var entry = Open(slot);
        entry.State = entry.Saved = entry.Effect.Save();
        return slot with { State = entry.State };
    }

    /// <summary>Makes any plug-ins that are missing, and gives them all the settings that the project has for them.</summary>
    /// <returns>What went wrong.</returns>
    public IReadOnlyList<string> Load(Project project)
    {
        var problems = new List<string>();
        foreach (var slot in project.Tracks.SelectMany(t => t.Effects).Where(e => e.Plugin != null && !failed.Contains(e.Id)))
        {
            try
            {
                if (!entries.TryGetValue(slot.Id, out var entry))
                    entry = Open(slot);
                if (entry.State == slot.State || slot.State == null)
                    continue;
                // Even if it doesn't work, there is no point in trying again.
                entry.State = slot.State;
                entry.QuietUntil = Environment.TickCount64 + SettleMilliseconds;
                entry.Effect.Load(slot.State);
                entry.Saved = entry.Effect.Save();
                entry.HasChanged = false;
            }
            catch (Exception ex)
            {
                // It could be anything, as this runs other people's code.
                if (!entries.ContainsKey(slot.Id))
                    failed.Add(slot.Id);
                problems.Add($"{slot.Plugin!.Name}: {ex.Message}");
            }
        }
        return problems;
    }

    /// <summary>Updates a project with the settings of the plug-ins that have changed.</summary>
    /// <param name="project">The project.</param>
    /// <param name="alsoCheck">Others to look at, which might not have said that they have changed.</param>
    /// <returns>The same project if none have.</returns>
    public Project Save(Project project, IEnumerable<Guid> alsoCheck)
    {
        foreach (var slot in project.Tracks.SelectMany(t => t.Effects).Where(e => e.Plugin != null).ToArray())
        {
            if (!entries.TryGetValue(slot.Id, out var entry) || !(entry.HasChanged || alsoCheck.Contains(slot.Id)))
                continue;
            entry.HasChanged = false;
            string state;
            try
            {
                state = entry.Effect.Save();
            }
            catch (Exception)
            {
                continue; // the last ones that it saved are better than nothing
            }
            if (state == entry.Saved)
                continue;
            entry.State = entry.Saved = state;
            project = project.ChangeEffect(slot.Id, e => e with { State = state });
        }
        return project;
    }

    /// <summary>
    /// Some plug-ins add things such as the size of their window to their settings when it opens. The user
    /// hasn't changed anything, so this keeps it from looking as if they had.
    /// </summary>
    public void OnWindowOpened(Guid effect)
    {
        if (!entries.TryGetValue(effect, out var entry) || entry.HasChanged)
            return;
        try
        {
            entry.Saved = entry.Effect.Save();
        }
        catch (Exception)
        {
            // It may look as if it has changed after all.
        }
    }

    /// <summary>Gets a plug-in, or null if it couldn't be loaded.</summary>
    public IPluginEffect? Get(Guid effect) => entries.GetValueOrDefault(effect)?.Effect;

    /// <summary>Finds a plug-in that has stopped working since this was last called.</summary>
    public string? TakeProblem()
    {
        foreach (var entry in entries.Values)
        {
            if (entry.Effect.Problem is { } problem && reported.Add(entry.Effect))
                return $"{entry.Name} has stopped working: {problem}";
        }
        return null;
    }

    /// <summary>Only once nothing is playing them, and their windows are closed.</summary>
    public void Dispose()
    {
        units.Clear();
        foreach (var entry in entries.Values)
            entry.Effect.Dispose();
        entries.Clear();
    }

    /// <summary>Any thread can use this.</summary>
    internal EffectUnit? Find(Guid effect) => units.GetValueOrDefault(effect);

    private Entry Open(EffectSlot slot)
    {
        var effect = open(slot.Plugin!);
        var unit = new EffectUnit(effect, [], []);
        try
        {
            unit.Configure(NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2));
        }
        catch
        {
            effect.Dispose();
            throw;
        }
        unit.Start(EffectCatalog.GetSettings(slot));
        var entry = new Entry(slot.Plugin!.Name, effect);
        effect.Changed += () =>
        {
            if (Environment.TickCount64 < entry.QuietUntil)
                return;
            entry.HasChanged = true;
            Changed?.Invoke();
        };
        effect.LatencyChanged += () =>
        {
            units[slot.Id] = units[slot.Id].WithNewLatency();
            LatencyChanged?.Invoke();
        };
        units[slot.Id] = unit;
        entries[slot.Id] = entry;
        return entry;
    }

    private sealed class Entry(string name, IPluginEffect effect)
    {
        public string Name => name;

        public IPluginEffect Effect => effect;

        /// <summary>The settings that the project has for it.</summary>
        public string? State { get; set; }

        /// <summary>What it saved when it had them, which isn't always the same.</summary>
        public string? Saved { get; set; }

        public bool HasChanged { get; set; }

        public long QuietUntil { get; set; }
    }
}

/// <summary>Takes the place of a plug-in that isn't there.</summary>
internal sealed class PassThrough : IAudioEffect
{
    public int LatencySamples => 0;

    public void Configure(NAudio.Wave.WaveFormat format)
    {
    }

    public void Process(Span<float> buffer)
    {
    }

    public void Reset()
    {
    }
}
