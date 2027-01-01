using System;
using System.IO;
using System.Linq;
using System.Threading;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class PlayerTests : IDisposable
{
    private const int Rate = TestAudio.Rate;

    private readonly TestAudio files = new();
    private readonly Playlist playlist = new();
    private readonly Player player;

    public PlayerTests() => player = new(Rate, (after, skip) => playlist.Order.Next(after, skip));

    public void Dispose()
    {
        player.Dispose();
        files.Dispose();
    }

    [TestCase(64)]
    [TestCase(480)]
    [TestCase(5000)]
    public void TracksFollowOnWithoutAGap(int block)
    {
        // One tone, cut into pieces, one of which is shorter than the player's blocks.
        int[] cuts = [0, 30001, 30100, 70000, 100000];
        for (var i = 1; i < cuts.Length; i++)
        {
            var start = cuts[i - 1];
            playlist.Add([files.MakeTrack($"{i}.wav", cuts[i] - start, n => Tone(start + n))]);
        }
        player.Play(playlist.Tracks[0]);
        var audio = TestAudio.Play(player, 100000, block);
        for (var i = 0; i < audio.Length; i++)
        {
            if (audio[i] != Tone(i))
                Assert.Fail($"Different at {i}");
        }
        Assert.That(TestAudio.Play(player, 1000).All(s => s == 0));
        Assert.That(player.Status, Is.EqualTo(new PlayerStatus(playlist.Tracks[^1], playlist.Tracks[^1].Duration!.Value, true)));
        Assert.That(player.Dropouts, Is.Zero);
    }

    [Test]
    [Platform("Win")]
    public void AnAlbumOfMp3sHasNoGaps()
    {
        playlist.Add([new Track(TestAudio.TestFile("sweep-1.mp3")), new Track(TestAudio.TestFile("sweep-2.mp3"))]);
        player.Play(playlist.Tracks[0]);
        var audio = TestAudio.Play(player, TestAudio.SweepEnd);
        Assert.That(TestAudio.Difference(audio, TestAudio.Sweep), Is.LessThan(0.02));
        var join = audio.AsSpan(TestAudio.SweepSplit - 200, 400);
        Assert.That(TestAudio.Difference(join, i => TestAudio.Sweep(TestAudio.SweepSplit - 200 + i)), Is.LessThan(0.05), "around the join");
    }

    [Test]
    public void TheTrackChangesWhenItIsHeardRatherThanDecoded()
    {
        playlist.Add([files.MakeTrack("a.wav", 10000, Tone), files.MakeTrack("b.wav", 10000, Tone)]);
        player.Play(playlist.Tracks[0]);
        TestAudio.Play(player, 9000);
        Assert.That(player.WaitUntilReady(11000));
        Assert.That(player.Status.Track, Is.SameAs(playlist.Tracks[0]));
        Assert.That(player.Status.Position.TotalSeconds, Is.EqualTo(9000.0 / Rate).Within(1e-6));
        TestAudio.Play(player, 2000);
        Assert.That(player.Status.Track, Is.SameAs(playlist.Tracks[1]));
        Assert.That(player.Status.Position.TotalSeconds, Is.EqualTo(1000.0 / Rate).Within(1e-6));
    }

    [Test]
    public void TracksAtOtherRatesAreConverted()
    {
        playlist.Add([
            files.MakeTrack("a.wav", Rate / 2, Tone),
            files.MakeTrack("b.wav", 24000, n => Tone(n * Rate / 48000.0), 48000),
            files.MakeTrack("c.wav", 24000, n => Tone((n + 24000) * Rate / 48000.0), 48000),
        ]);
        player.Play(playlist.Tracks[0]);
        var audio = TestAudio.Play(player, Rate * 3 / 2 - 100);
        // Away from where the rate changes.
        Assert.That(TestAudio.Difference(audio.AsSpan(0, Rate / 2), i => Tone(i)), Is.Zero);
        Assert.That(TestAudio.Difference(audio.AsSpan(Rate / 2 + 100, Rate - 300), i => Tone(i + 100)), Is.LessThan(0.002));
        Assert.That(player.Status.Track, Is.SameAs(playlist.Tracks[2]));
        Assert.That(player.Status.Position.TotalSeconds, Is.EqualTo(0.5 - 100.0 / Rate).Within(0.001));
    }

    [Test]
    public void SeekingAndPausingDoNotClick()
    {
        playlist.Add([files.MakeTrack("a.wav", Rate * 20, Tone)]);
        player.Play(playlist.Tracks[0]);
        var audio = TestAudio.Play(player, 5000).ToList();
        foreach (var target in new[] { 15.0, 3.3, 0 })
        {
            player.Seek(TimeSpan.FromSeconds(target));
            Assert.That(player.Status.Position.TotalSeconds, Is.EqualTo(target), "shown at once");
            audio.AddRange(TestAudio.Play(player, 5000));
        }
        player.IsPaused = true;
        audio.AddRange(TestAudio.Play(player, 2000));
        var paused = player.Status.Position;
        Assert.That(audio[^1], Is.Zero);
        audio.AddRange(TestAudio.Play(player, 2000));
        Assert.That(player.Status.Position, Is.EqualTo(paused));
        player.IsPaused = false;
        audio.AddRange(TestAudio.Play(player, 2000));
        player.Volume = 0.2f;
        audio.AddRange(TestAudio.Play(player, 5000));
        AssertSmooth([.. audio]);
        Assert.That(player.Dropouts, Is.Zero);
    }

    [Test]
    public void TheEqualizerIsHeardStraightAway()
    {
        playlist.Add([files.MakeTrack("a.wav", 30000, n => (float)(0.1 * Math.Sin(n * 2 * Math.PI * 1000 / TestAudio.Rate)))]);
        player.Play(playlist.Tracks[0]);
        Assert.That(TestAudio.Play(player, 5000).Max(), Is.EqualTo(0.1).Within(0.001));
        player.SetEqualizer(new EqualizerSettings(true, 0, false, [0, 0, 0, 0, 0, 12, 0, 0, 0, 0]));
        TestAudio.Play(player, 2000);
        Assert.That(TestAudio.Play(player, 2000).Max(), Is.EqualTo(0.398).Within(0.01));
    }

    [Test]
    public void ShowsWhatIsHeardWhateverTheVolume()
    {
        playlist.Add([files.MakeTrack("a.wav", 20000, n => n / 20000f)]);
        player.Volume = 0;
        player.Play(playlist.Tracks[0]);
        TestAudio.Play(player, 10000);
        var recent = new float[200];
        // So long ago that it can only be the oldest that is kept, or so recent that it is the last block.
        player.CopyRecent(recent, TimeSpan.Zero);
        Assert.That(recent[^1], Is.EqualTo(9999 / 20000f).Within(1e-6));
        Assert.That(recent[0], Is.EqualTo(9900 / 20000f).Within(1e-6));
        player.CopyRecent(recent, TimeSpan.FromSeconds(100));
        Assert.That(recent[^1], Is.Zero, "before it started");
    }

    [Test]
    public void SeekingWhilePausedStaysSilent()
    {
        playlist.Add([files.MakeTrack("a.wav", Rate * 3, _ => 0.5f)]);
        player.Play(playlist.Tracks[0]);
        TestAudio.Play(player, 1000);
        player.IsPaused = true;
        TestAudio.Play(player, 1000);
        player.Seek(TimeSpan.FromSeconds(2));
        Assert.That(TestAudio.Play(player, 1000).All(s => s == 0));
        Assert.That(player.Status.Position, Is.EqualTo(TimeSpan.FromSeconds(2)));
        player.IsPaused = false;
        Assert.That(TestAudio.Play(player, 2000)[^1], Is.EqualTo(0.5f));
    }

    [Test]
    public void FilesThatWillNotPlayAreSkippedAndSayWhy()
    {
        playlist.Add([
            new Track(Path.Combine(files.Folder, "missing.wav")),
            files.MakeTrack("good.wav", 5000, _ => 0.5f),
            files.MakeTrack("empty.wav", 0, _ => 0),
            new Track("https://example.com/radio"),
            files.MakeTrack("last.wav", 5000, _ => 0.25f),
        ]);
        player.Play(playlist.Tracks[0]);
        var audio = TestAudio.Play(player, 10000);
        Assert.That(audio, Is.EqualTo(Enumerable.Repeat(0.5f, 5000).Concat(Enumerable.Repeat(0.25f, 5000))));
        Assert.That(playlist.Tracks.Select(t => t.Error != null), Is.EqualTo(new[] { true, false, false, true, false }));
    }

    [Test]
    public void AListWhereNothingWorksStops([Values] LoopMode loop)
    {
        playlist.Loop = loop;
        playlist.Add([
            new Track(Path.Combine(files.Folder, "missing.wav")),
            files.MakeTrack("empty.wav", 0, _ => 0),
            new Track(Path.Combine(files.Folder, "missing too.wav")),
        ]);
        player.Play(playlist.Tracks[0]);
        Assert.That(SpinWait.SpinUntil(() => player.Status.IsFinished, 5000));
    }

    [Test]
    public void LoopingRepeatsTheTrack()
    {
        playlist.Loop = LoopMode.One;
        playlist.Add([files.MakeTrack("a.wav", 1000, n => n / 1000f), files.MakeTrack("b.wav", 1000, _ => -1)]);
        player.Play(playlist.Tracks[0]);
        var audio = TestAudio.Play(player, 10000);
        Assert.That(TestAudio.Difference(audio, i => i % 1000 / 1000f), Is.Zero);
    }

    [Test]
    public void PlayingSomethingElseWinsOverWhatWasStarting()
    {
        var tracks = Enumerable.Range(1, 9).Select(i => files.MakeTrack($"{i}.wav", 5000, _ => i / 10f)).ToArray();
        playlist.Add(tracks);
        for (var i = 0; i < 200; i++)
        {
            player.Play(tracks[i % 8]);
            if (i % 7 == 0)
                TestAudio.Play(player, 100);
        }
        player.Play(tracks[8]);
        var audio = TestAudio.Play(player, 3000);
        Assert.That(audio[^1], Is.EqualTo(0.9f));
        Assert.That(player.Status.Track, Is.SameAs(tracks[8]));
    }

    [Test]
    public void StoppingForgetsTheTrack()
    {
        playlist.Add([files.MakeTrack("a.wav", 50000, Tone)]);
        player.Play(playlist.Tracks[0]);
        TestAudio.Play(player, 1000);
        player.Stop();
        Assert.That(SpinWait.SpinUntil(() => player.Status is { Track: null } && player.WaitUntilReady(0), 5000));
        TestAudio.Play(player, 1000);
        Assert.That(TestAudio.Play(player, 1000).All(s => s == 0));
        // The file isn't held open.
        File.Delete(playlist.Tracks[0].Path);
    }

    private static float Tone(int frame) => Tone((double)frame);

    private static float Tone(double frame) => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * frame / Rate));

    /// <summary>A jump would be far bigger than the steepest part of the tone.</summary>
    private static void AssertSmooth(float[] audio)
    {
        for (var i = 1; i < audio.Length; i++)
            Assert.That(Math.Abs(audio[i] - audio[i - 1]), Is.LessThan(0.04f), $"at {i}");
    }
}
