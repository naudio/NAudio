using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace NAudioMediaPlayer.Engine;

/// <summary>The tracks to play. Only one thread can change it, but any can use its <see cref="Order"/>.</summary>
public sealed class Playlist
{
    private readonly ObservableCollection<Track> tracks = [];
    private readonly Random random;
    private List<Track> order = [];
    private volatile PlayOrder published = PlayOrder.Empty;
    private Track? current;
    private bool isShuffled;
    private LoopMode loop;

    public Playlist(Random? random = null)
    {
        this.random = random ?? new Random();
        Tracks = new(tracks);
    }

    public ReadOnlyObservableCollection<Track> Tracks { get; }

    /// <summary>What plays after what, as of now.</summary>
    public PlayOrder Order => published;

    /// <summary>The track that is playing. It can have been removed from the list since it started.</summary>
    public Track? Current
    {
        get => current;
        set
        {
            if (current == value)
                return;
            current = value;
            Publish();
        }
    }

    public LoopMode Loop
    {
        get => loop;
        set
        {
            loop = value;
            Publish();
        }
    }

    /// <summary>Shuffling plays every track once, starting with the current one. It doesn't rearrange the list.</summary>
    public bool IsShuffled
    {
        get => isShuffled;
        set
        {
            if (isShuffled == value)
                return;
            isShuffled = value;
            if (value)
                Shuffle();
            Publish();
        }
    }

    public void Add(IEnumerable<Track> added) => Insert(tracks.Count, added);

    public void Insert(int index, IEnumerable<Track> added)
    {
        // Anywhere among those still to come, so that they all get played.
        var played = current == null ? 0 : order.IndexOf(current) + 1;
        foreach (var track in added)
        {
            tracks.Insert(index++, track);
            if (isShuffled)
                order.Insert(random.Next(played, order.Count + 1), track);
        }
        Publish();
    }

    public void Remove(IEnumerable<Track> removed)
    {
        foreach (var track in removed.ToArray())
            tracks.Remove(track);
        Publish();
    }

    public void Clear()
    {
        tracks.Clear();
        Publish();
    }

    /// <summary>Moves some tracks together, keeping them in the same order as each other.</summary>
    /// <param name="moved">The tracks, in any order.</param>
    /// <param name="index">The track to put them before, counting from before any have moved.</param>
    public void Move(IEnumerable<Track> moved, int index)
    {
        var chosen = moved.ToHashSet();
        var above = tracks.Take(index).Where(chosen.Contains).Reverse().ToArray();
        var below = tracks.Skip(index).Where(chosen.Contains).ToArray();
        var target = index;
        foreach (var track in above)
            tracks.Move(tracks.IndexOf(track), --target);
        target = index;
        foreach (var track in below)
            tracks.Move(tracks.IndexOf(track), target++);
        Publish();
    }

    public void Sort(IComparer<Track> comparer)
    {
        var sorted = tracks.Order(comparer).ToArray();
        tracks.Clear();
        foreach (var track in sorted)
            tracks.Add(track);
        Publish();
    }

    private void Shuffle()
    {
        var shuffled = tracks.ToArray();
        random.Shuffle(shuffled);
        order = [.. shuffled];
        if (current != null)
        {
            order.Remove(current);
            order.Insert(0, current);
        }
    }

    private void Publish()
    {
        var playable = tracks.ToHashSet();
        if (isShuffled)
        {
            order.RemoveAll(t => !playable.Contains(t) && t != current);
        }
        else
        {
            var before = order;
            order = [.. tracks];
            if (current != null && !playable.Contains(current))
            {
                // Keep the place of a removed track until it stops playing.
                var follower = before.Skip(before.IndexOf(current) + 1).FirstOrDefault(playable.Contains);
                order.Insert(follower == null ? order.Count : order.IndexOf(follower), current);
            }
        }
        published = new PlayOrder([.. order], playable, current, loop);
    }
}
