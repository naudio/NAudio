using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// Downloads the few tracks that are about to be needed, if they are only online, and then finds their details.
/// OneDrive and others download a file when it is read, so that is all it does.
/// </summary>
/// <param name="open">Opens a file, if not in the usual way.</param>
public sealed class TrackDownloader(Func<string, Stream>? open = null) : IDisposable
{
    private readonly Func<string, Stream> open = open ?? File.OpenRead;
    private CancellationTokenSource stop = new();

    /// <summary>A track is on this computer, whether or not it had to be downloaded. It is raised on another thread.</summary>
    public event Action<Track>? Ready;

    /// <summary>Gets some tracks, one at a time. Any from last time that are still waiting are forgotten.</summary>
    public Task Prepare(IReadOnlyList<Track> tracks)
    {
        stop.Cancel();
        stop = new CancellationTokenSource();
        var token = stop.Token;
        // Nothing can interrupt a read, so this doesn't wait for the last lot to stop.
        return Task.Run(() =>
        {
            foreach (var track in tracks)
            {
                if (!token.IsCancellationRequested && Get(track, token))
                    Ready?.Invoke(track);
            }
        }, CancellationToken.None);
    }

    public void Dispose() => stop.Cancel();

    private bool Get(Track track, CancellationToken token)
    {
        if (Track.IsUrl(track.Path))
            return false;
        try
        {
            // The player could have finished downloading it already, in which case it still needs its details.
            if (!track.IsUnread && !FileFinder.IsOnlineOnly(track.Path))
                return true;
            using (var file = open(track.Path))
            {
                var buffer = new byte[1 << 16];
                while (file.Read(buffer) > 0)
                {
                    if (token.IsCancellationRequested)
                        return false;
                }
            }
            TrackScanner.Scan(track, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The player will say what is wrong if it gets that far.
            return false;
        }
    }
}
