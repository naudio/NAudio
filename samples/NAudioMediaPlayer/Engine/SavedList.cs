using System;
using System.Collections.Generic;

namespace NAudioMediaPlayer.Engine;

/// <summary>A list of tracks that can be gone back to.</summary>
/// <param name="Id">What its file is called, without the extension.</param>
/// <param name="Name">What to call it.</param>
/// <param name="Source">The folder or playlist file it came from, or null if it was put together by hand.</param>
public sealed record SavedList(string Id, string Name, string? Source)
{
    /// <summary>When it was last used, in UTC.</summary>
    public DateTime LastUsed { get; init; }

    public int Count { get; init; }

    /// <summary>The number of the track that was last played, from 0, or -1.</summary>
    public int Current { get; init; } = -1;

    /// <summary>Whether it has been changed since it was opened.</summary>
    public bool IsEdited { get; init; }

    /// <summary>Files that were taken out, so that looking in the folder again doesn't bring them back.</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];

    public static SavedList Create(string name, string? source = null) => new(Guid.NewGuid().ToString("N"), name, source);
}
