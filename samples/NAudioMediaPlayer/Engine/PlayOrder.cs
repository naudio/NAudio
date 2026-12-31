using System;
using System.Collections.Generic;

namespace NAudioMediaPlayer.Engine;

public enum LoopMode
{
    Off,
    All,
    One,
}

/// <summary>
/// What plays after what. It never changes, so the player's thread can use one while the playlist makes another.
/// </summary>
public sealed class PlayOrder
{
    private readonly Track[] order;
    private readonly HashSet<Track> playable;
    private readonly Track? current;
    private readonly LoopMode loop;

    /// <param name="order">The tracks, in the order they play. It can include the current track after its removal, to keep the place.</param>
    /// <param name="playable">The tracks that are in the playlist.</param>
    /// <param name="current">The track that is playing.</param>
    /// <param name="loop">What happens at the end.</param>
    internal PlayOrder(Track[] order, HashSet<Track> playable, Track? current, LoopMode loop)
    {
        this.order = order;
        this.playable = playable;
        this.current = current;
        this.loop = loop;
    }

    public static PlayOrder Empty { get; } = new([], [], null, LoopMode.Off);

    /// <summary>The track to play after another, or null at the end.</summary>
    /// <param name="after">Null for the first track.</param>
    /// <param name="skip">True to move on even if one track is looping, as the Next button does.</param>
    public Track? Next(Track? after, bool skip)
    {
        if (!skip && loop == LoopMode.One && after != null && playable.Contains(after))
            return after;
        return Find(after, 1);
    }

    /// <summary>The track before another, or null at the start.</summary>
    public Track? Previous(Track? before) => Find(before, -1);

    private Track? Find(Track? from, int step)
    {
        var index = from == null ? -1 : Array.IndexOf(order, from);
        // It has been removed since it was asked for, so carry on from what is playing.
        if (index < 0 && from != null && current != null)
            index = Array.IndexOf(order, current);
        if (index < 0 && step < 0)
            index = 0;
        for (var i = 1; i <= order.Length; i++)
        {
            var next = index + i * step;
            if (loop == LoopMode.Off && (next < 0 || next >= order.Length))
                return null;
            var track = order[(next % order.Length + order.Length) % order.Length];
            if (playable.Contains(track))
                return track;
        }
        return null;
    }
}
