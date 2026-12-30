using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace NAudioDaw.Engine;

/// <summary>
/// Everything in a project. It never changes: each edit makes a new one that shares whatever
/// stayed the same, so undo only has to keep the old ones, and the audio thread can go on
/// playing one while the next is made. All positions and lengths are in frames.
/// </summary>
public sealed record Project(int SampleRate, ImmutableArray<Track> Tracks)
{
    public const float SilentDb = -60f;
    public const float HighestLevelDb = 12f;

    public double Tempo { get; init; } = 120;

    public int BeatsPerBar { get; init; } = 4;

    public float MasterDb { get; init; }

    /// <summary>What the tracks can send to.</summary>
    public EffectSlot Reverb { get; init; } = new(EffectCatalog.Reverb);

    public EffectSlot Delay { get; init; } = new(EffectCatalog.Delay);

    /// <summary>Stops the mix from being too loud. It comes after the master level.</summary>
    public EffectSlot Limiter { get; init; } = new(EffectCatalog.Limiter);

    /// <summary>Where the last clip ends.</summary>
    [JsonIgnore]
    public long Length => Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty().Max();

    public static Project Create(int sampleRate) => new(sampleRate, []);
}

/// <summary>One channel of the mixer, and the clips on it. Clips that overlap are mixed together.</summary>
public sealed record Track(string Name)
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public ImmutableArray<Clip> Clips { get; init; } = [];

    /// <summary><see cref="Project.SilentDb"/> or less is silent.</summary>
    public float LevelDb { get; init; }

    /// <summary>From -1 (left) to 1 (right).</summary>
    public float Pan { get; init; }

    public bool IsMuted { get; init; }

    /// <summary>They run in this order, before the level.</summary>
    public ImmutableArray<EffectSlot> Effects { get; init; } = [];

    /// <summary>How much to send to the reverb, after the level and pan.</summary>
    public float ReverbDb { get; init; } = Project.SilentDb;

    public float DelayDb { get; init; } = Project.SilentDb;

    /// <summary>The first input to record from, starting at zero.</summary>
    public int Input { get; init; }

    /// <summary>Record from the input after it as well.</summary>
    public bool IsInputStereo { get; init; }

    /// <summary>While any track is soloed, only those that are can be heard. This overrides muting.</summary>
    public bool IsSoloed { get; init; }
}

/// <summary>An effect and its settings.</summary>
/// <param name="Type">One of the names in <see cref="EffectCatalog"/>, or <see cref="EffectCatalog.Plugin"/>.</param>
public sealed record EffectSlot(string Type)
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public bool IsOn { get; init; } = true;

    /// <summary>The settings that have been changed, by name.</summary>
    public ImmutableSortedDictionary<string, float> Settings { get; init; } = ImmutableSortedDictionary<string, float>.Empty;

    /// <summary>Only for a plug-in.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PluginInfo? Plugin { get; init; }

    /// <summary>All of a plug-in's settings, in a form that only it understands.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? State { get; init; }

    [JsonIgnore]
    public string Name => Plugin?.Name ?? Type;
}

/// <summary>Part of an audio file, placed on the timeline. Editing it never changes the file.</summary>
/// <param name="File">The full path, or one relative to the project's folder if the file is part of the project.</param>
/// <param name="FileFrames">The length of the whole file, which limits how far the clip can be extended.</param>
public sealed record Clip(string File, long FileFrames)
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Null to go by the name of the file.</summary>
    public string? Name { get; init; }

    [JsonIgnore]
    public string DisplayName => Name ?? Path.GetFileNameWithoutExtension(File);

    /// <summary>Where it starts on the timeline.</summary>
    public long Start { get; init; }

    /// <summary>Where it starts in the file.</summary>
    public long Offset { get; init; }

    public long Length { get; init; } = FileFrames;

    public float GainDb { get; init; }

    public long FadeIn { get; init; }

    public long FadeOut { get; init; }

    [JsonIgnore]
    public long End => Start + Length;
}
