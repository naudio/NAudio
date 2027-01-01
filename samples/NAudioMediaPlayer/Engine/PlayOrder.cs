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
    private readonly Track[] queue;
    private readonly Track? current;
    private readonly Track? place;
    private readonly LoopMode loop;

    /// <param name="order">The tracks, in the order they play. It can include the place after its removal, to keep it.</param>
    /// <param name="playable">The tracks that are in the playlist.</param>
    /// <param name="queue">The tracks to play before carrying on with the order. The current track isn't one of them.</param>
    /// <param name="current">The track that is playing.</param>
    /// <param name="place">How far the order has got to, which is the current track unless that came from the queue.</param>
    /// <param name="loop">What happens at the end.</param>
    internal PlayOrder(Track[] order, HashSet<Track> playable, Track[] queue, Track? current, Track? place, LoopMode loop)
    {
        this.order = order;
        this.playable = playable;
        this.queue = queue;
        this.current = current;
        this.place = place;
        this.loop = loop;
    }

    public static PlayOrder Empty { get; } = new([], [], [], null, null, LoopMode.Off);

    /// <summary>The track to play after another, or null at the end.</summary>
    /// <param name="after">Null for the first track.</param>
    /// <param name="skip">True to move on even if one track is looping, as the Next button does.</param>
    public Track? Next(Track? after, bool skip)
    {
        // The player asks before a track is heard, so it can be some way through the queue already.
        var queued = after == null ? -1 : Array.IndexOf(queue, after);
        var from = after;
        if (queued >= 0 || after == current)
        {
            if (queued + 1 < queue.Length)
                return queue[queued + 1];
            from = place;
            for (var i = 0; i <= queued; i++)
                from = Follow(from, queue[i]);
        }
        if (!skip && loop == LoopMode.One && from != null && playable.Contains(from))
            return from;
        return Find(from, 1);
    }

    /// <summary>The track before another, or null at the start.</summary>
    public Track? Previous(Track? before)
    {
        // Before one from the queue is wherever it was when that started.
        if (before == current && place != current && place != null && playable.Contains(place))
            return place;
        return Find(before == current ? place : before, -1);
    }

    /// <summary>
    /// Where the order has got to once a track from the queue has played. That is where it was already, unless the track
    /// was next anyway, as it shouldn't play twice in a row.
    /// </summary>
    internal Track? Follow(Track? from, Track queued) => Find(from, 1) == queued ? queued : from;

    private Track? Find(Track? from, int step)
    {
        var index = from == null ? -1 : Array.IndexOf(order, from);
        // It has been removed since it was asked for, so carry on from what is playing.
        if (index < 0 && from != null && place != null)
            index = Array.IndexOf(order, place);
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
