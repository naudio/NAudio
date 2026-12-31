using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace NAudioMediaPlayer.Engine;

/// <summary>Finds the names and lengths of tracks in the background, in the order they were added.</summary>
public sealed class TrackScanner : IDisposable
{
    private readonly Channel<Track> waiting = Channel.CreateUnbounded<Track>();
    private readonly CancellationTokenSource stop = new();
    private int unfinished;

    public TrackScanner() => _ = Task.Run(RunAsync);

    /// <summary>Whether there are tracks that it hasn't looked at yet.</summary>
    public bool IsBusy => Volatile.Read(ref unfinished) > 0;

    public void Add(IEnumerable<Track> tracks)
    {
        foreach (var track in tracks)
        {
            Interlocked.Increment(ref unfinished);
            waiting.Writer.TryWrite(track);
        }
    }

    /// <summary>Fills in what can be found. If it can't be read, that only matters when it is played.</summary>
    /// <param name="track">The track to fill in.</param>
    /// <param name="canDownload">Whether to read a file that is only online, which downloads it.</param>
    public static void Scan(Track track, bool canDownload = false)
    {
        if (Track.IsUrl(track.Path))
            return;
        try
        {
            // Looking inside would download it, and there could be a whole library of them.
            track.IsUnread = !canDownload && FileFinder.IsOnlineOnly(track.Path);
            if (track.IsUnread)
                return;
            if (TagReader.Read(track.Path) is { } tags)
            {
                // A playlist's title has the artist in it as well, so replace them together.
                if (tags.Title != null)
                    (track.Artist, track.Title) = (tags.Artist, tags.Title);
                (track.Album, track.AlbumArtist) = (tags.Album, tags.AlbumArtist);
                (track.Number, track.Disc) = (tags.Number, tags.Disc);
                track.HasTags = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return;
        }
        try
        {
            using var reader = AudioFiles.Open(track.Path);
            track.Duration = reader.Duration;
        }
        catch (Exception)
        {
            // Codecs can throw anything.
        }
    }

    public void Dispose()
    {
        waiting.Writer.TryComplete();
        stop.Cancel();
    }

    private async Task RunAsync()
    {
        try
        {
            await foreach (var track in waiting.Reader.ReadAllAsync(stop.Token))
            {
                Scan(track);
                Interlocked.Decrement(ref unfinished);
            }
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
    }
}
