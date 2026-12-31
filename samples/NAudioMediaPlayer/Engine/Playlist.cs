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
    private readonly List<Track> queue = [];
    private Track? current;

    /// <summary>How far the order has got to. A track from the queue doesn't change this, so that it can carry on afterwards.</summary>
    private Track? place;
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
            if (value != null && queue.Remove(value))
            {
                // Any that wouldn't play have been passed over.
                queue.RemoveAll(t => t.Error != null);
                PlaceQueued(value);
            }
            else
            {
                place = value;
            }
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
        var played = place == null ? 0 : order.IndexOf(place) + 1;
        foreach (var track in added)
        {
            tracks.Insert(index++, track);
            if (isShuffled)
                order.Insert(random.Next(played, order.Count + 1), track);
        }
        Publish();
    }

    /// <summary>
    /// Plays some tracks after the current one, and after any others that are waiting like this. Then it goes back to where
    /// it was. If they are all waiting already, this takes them out again.
    /// </summary>
    public void PlayNext(IEnumerable<Track> chosen)
    {
        var wanted = chosen.Where(t => t != current && tracks.Contains(t)).ToArray();
        if (wanted.All(queue.Contains))
            queue.RemoveAll(wanted.Contains);
        else
            queue.AddRange(wanted.Except(queue));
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
        if (place != null)
        {
            order.Remove(place);
            order.Insert(0, place);
        }
    }

    private void PlaceQueued(Track track)
    {
        // Shuffling plays everything once, so it can't come round again later.
        if (isShuffled && order.IndexOf(track) > (place == null ? -1 : order.IndexOf(place)))
        {
            order.Remove(track);
            order.Insert(place == null ? 0 : order.IndexOf(place) + 1, track);
            place = track;
        }
        else
        {
            place = published.Follow(place, track);
        }
    }

    private void Publish()
    {
        var playable = tracks.ToHashSet();
        if (isShuffled)
        {
            order.RemoveAll(t => !playable.Contains(t) && t != place);
        }
        else
        {
            var before = order;
            order = [.. tracks];
            if (place != null && !playable.Contains(place))
            {
                // Keep the place of a removed track until it stops playing.
                var follower = before.Skip(before.IndexOf(place) + 1).FirstOrDefault(playable.Contains);
                order.Insert(follower == null ? order.Count : order.IndexOf(follower), place);
            }
        }
        queue.RemoveAll(t => !playable.Contains(t));
        foreach (var track in tracks)
            track.QueueNumber = queue.IndexOf(track) is >= 0 and var index ? index + 1 : null;
        published = new PlayOrder([.. order], playable, [.. queue], current, place, loop);
    }
}
