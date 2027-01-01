using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

/// <summary>Files marked as offline stand in for those that are only in the cloud.</summary>
[TestFixture]
[Platform("Win")]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class DownloadTests : IDisposable
{
    private readonly TestAudio files = new();
    private readonly List<string> opened = [];

    private static TrackTags Tags => TagReader.Read(TestAudio.TestFile("sweep-1.mp3"))!;

    public void Dispose() => files.Dispose();

    [Test]
    public async Task DetailsAreFoundOnceATrackIsDownloaded()
    {
        var track = MakeOnlineTrack("a.mp3");
        TrackScanner.Scan(track);
        Assert.That((track.Title, track.Duration), Is.EqualTo(((string?)null, (TimeSpan?)null)), "it would have been downloaded");
        var ready = await PrepareAsync(track);
        Assert.That((track.Title, track.Artist), Is.EqualTo((Tags.Title, Tags.Artist)));
        Assert.That(track.Duration, Is.Not.Null);
        Assert.That(ready, Is.EqualTo(new[] { track }));
    }

    [Test]
    public async Task DetailsAreStillFoundIfThePlayerDownloadedItFirst()
    {
        var track = MakeOnlineTrack("a.mp3");
        TrackScanner.Scan(track);
        File.SetAttributes(track.Path, FileAttributes.Normal);
        await PrepareAsync(track);
        Assert.That(track.Title, Is.EqualTo(Tags.Title));
    }

    [Test]
    public async Task OnlyWhatIsNeededIsRead()
    {
        var local = files.MakeTrack("local.wav", 10, _ => 0);
        var next = MakeOnlineTrack("next.mp3");
        MakeOnlineTrack("other.mp3");
        var ready = await PrepareAsync(local, next);
        Assert.That(opened, Is.EqualTo(new[] { next.Path }));
        Assert.That(ready, Is.EqualTo(new[] { local, next }));
        opened.Clear();
        File.Delete(next.Path);
        Assert.That(await PrepareAsync(next, local), Is.EqualTo(new[] { local }), "one that has gone doesn't stop the rest");
    }

    [Test]
    public async Task ChangingTrackGivesUpOnTheLastOnes()
    {
        var tracks = new[] { "a.mp3", "b.mp3", "c.mp3" }.Select(MakeOnlineTrack).ToArray();
        using var started = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        using var downloader = new TrackDownloader(path =>
        {
            lock (opened)
                opened.Add(path);
            if (path == tracks[0].Path)
            {
                started.Set();
                resume.Wait(5000);
            }
            return File.OpenRead(path);
        });
        var first = downloader.Prepare([tracks[0], tracks[1]]);
        Assert.That(started.Wait(5000));
        // This has to work even though the first is stuck.
        await downloader.Prepare([tracks[2]]).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(tracks[2].Title, Is.EqualTo(Tags.Title));
        resume.Set();
        await first;
        Assert.That(opened, Is.EqualTo(new[] { tracks[0].Path, tracks[2].Path }));
    }

    [Test]
    public void CoversAreOnlyDownloadedWhenAsked()
    {
        var track = MakeOnlineTrack("a.mp3");
        var cover = Path.Combine(files.Folder, "cover.jpg");
        File.WriteAllBytes(cover, [1, 2, 3]);
        File.SetAttributes(cover, FileAttributes.Offline);
        Assert.That(CoverArt.Find(track.Path), Is.Null);
        Assert.That(CoverArt.Find(track.Path, true), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    private async Task<List<Track>> PrepareAsync(params Track[] tracks)
    {
        var ready = new List<Track>();
        using var downloader = new TrackDownloader(path =>
        {
            opened.Add(path);
            return File.OpenRead(path);
        });
        downloader.Ready += ready.Add;
        await downloader.Prepare(tracks);
        return ready;
    }

    private Track MakeOnlineTrack(string name)
    {
        var path = Path.Combine(files.Folder, name);
        File.Copy(TestAudio.TestFile("sweep-1.mp3"), path);
        File.SetAttributes(path, FileAttributes.Offline);
        return new Track(path);
    }
}
