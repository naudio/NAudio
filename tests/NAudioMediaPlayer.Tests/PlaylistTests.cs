using System;
using System.Linq;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class PlaylistTests
{
    private readonly Playlist playlist = new(new Random(1));

    [Test]
    public void PlaysInListOrderAndStopsAtTheEnd()
    {
        Fill("ABC");
        Assert.That(PlayedAfter(null), Is.EqualTo("ABC"));
        Assert.That(playlist.Order.Previous(Get('A')), Is.Null);
        Assert.That(playlist.Order.Previous(Get('C')), Is.SameAs(Get('B')));
    }

    [Test]
    public void LoopingAllWrapsRoundBothWays()
    {
        Fill("ABC");
        playlist.Loop = LoopMode.All;
        Assert.That(playlist.Order.Next(Get('C'), false), Is.SameAs(Get('A')));
        Assert.That(playlist.Order.Previous(Get('A')), Is.SameAs(Get('C')));
    }

    [Test]
    public void LoopingOneRepeatsUntilItIsSkipped()
    {
        Fill("AB");
        playlist.Loop = LoopMode.One;
        Assert.That(playlist.Order.Next(Get('A'), false), Is.SameAs(Get('A')));
        Assert.That(playlist.Order.Next(Get('A'), true), Is.SameAs(Get('B')));
        Assert.That(playlist.Order.Next(Get('B'), true), Is.SameAs(Get('A')));
    }

    [TestCase("B", 0, "BACDE")]
    [TestCase("B", 5, "ACDEB")]
    [TestCase("B", 1, "ABCDE")]
    [TestCase("B", 2, "ABCDE")]
    [TestCase("EA", 3, "BCAED")]
    [TestCase("BCD", 2, "ABCDE")]
    [TestCase("AB", 5, "CDEAB")]
    public void MovesTracksTogether(string moved, int index, string expected)
    {
        Fill("ABCDE");
        playlist.Move(moved.Select(Get).ToArray(), index);
        Assert.That(Names, Is.EqualTo(expected));
        Assert.That(PlayedAfter(null), Is.EqualTo(expected));
    }

    [Test]
    public void RemovingTheCurrentTrackKeepsItsPlace([Values] bool isShuffled)
    {
        Fill("ABCDE");
        playlist.IsShuffled = isShuffled;
        var order = PlayedAfter(null);
        var current = playlist.Current = Get(order[2]);
        // The one after goes too, and then something is added.
        playlist.Remove([current]);
        playlist.Remove([Get(order[3])]);
        Assert.That(playlist.Order.Next(current, false), Is.SameAs(Get(order[4])));
        Assert.That(playlist.Order.Previous(current), Is.SameAs(Get(order[1])));
        playlist.Loop = LoopMode.One;
        Assert.That(playlist.Order.Next(current, false), Is.SameAs(Get(order[4])), "it can't repeat");
        playlist.Current = Get(order[4]);
        playlist.Loop = LoopMode.All;
        Assert.That(playlist.Order.Next(playlist.Current, false), Is.SameAs(Get(order[0])));
    }

    [Test]
    public void ATrackRemovedWhileItIsWaitingToPlayDoesNotStopTheMusic()
    {
        Fill("ABC");
        playlist.Current = Get('A');
        var waiting = Get('B');
        playlist.Remove([waiting]);
        Assert.That(playlist.Order.Next(waiting, false), Is.SameAs(Get('C')));
    }

    [Test]
    public void ShufflingPlaysEverythingOnceFromTheCurrentTrack()
    {
        const string all = "ABCDEFGHIJ";
        Fill(all);
        playlist.Current = Get('E');
        playlist.IsShuffled = true;
        Assert.That(Names, Is.EqualTo(all), "the list itself stays as it was");
        var played = "E" + PlayedAfter(playlist.Current);
        Assert.That(played, Is.Not.EqualTo(all));
        Assert.That(played.Order(), Is.EqualTo(all));

        playlist.IsShuffled = false;
        Assert.That(PlayedAfter(playlist.Current), Is.EqualTo("FGHIJ"));
    }

    [Test]
    public void TracksAddedWhileShuffledAreStillToCome()
    {
        Fill("ABCDEFGH");
        playlist.IsShuffled = true;
        playlist.Current = Get(PlayedAfter(null)[5]);
        playlist.Add("XYZ".Select(c => new Track($@"C:\{c}.mp3")));
        var rest = PlayedAfter(playlist.Current);
        Assert.That("XYZ".All(rest.Contains), rest);
        Assert.That(rest, Has.Length.EqualTo(5));
    }

    [Test]
    public void TheSameFileCanBeInTheListTwice()
    {
        Fill("AA");
        Assert.That(playlist.Order.Next(playlist.Tracks[0], false), Is.SameAs(playlist.Tracks[1]));
        Assert.That(playlist.Order.Next(playlist.Tracks[1], false), Is.Null);
    }

    [Test]
    public void AnEmptyListHasNothingToPlay()
    {
        playlist.Loop = LoopMode.All;
        Assert.That(playlist.Order.Next(null, false), Is.Null);
        Assert.That(playlist.Order.Previous(null), Is.Null);
    }

    private string Names => string.Concat(playlist.Tracks.Select(t => t.DisplayName));

    private void Fill(string names) => playlist.Add(names.Select(c => new Track($@"C:\Music\{c}.mp3") { Title = c.ToString() }));

    private Track Get(char name) => playlist.Tracks.First(t => t.DisplayName == name.ToString());

    private string PlayedAfter(Track? track)
    {
        var played = "";
        while ((track = playlist.Order.Next(track, false)) != null)
            played += track.DisplayName;
        return played;
    }
}
