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

    [TestCase("A", "D", "DBCDE", Description = "It goes back to where it was")]
    [TestCase("A", "DB", "DBCDE")]
    [TestCase("A", "B", "BCDE", Description = "It was next anyway, so it only plays once")]
    [TestCase("A", "BC", "BCDE")]
    [TestCase("C", "A", "ADE")]
    [TestCase("E", "B", "B")]
    [TestCase("A", "A", "BCDE", Description = "It is already playing")]
    public void ChosenTracksPlayNext(string current, string chosen, string expected)
    {
        Fill("ABCDE");
        playlist.Current = Get(current[0]);
        foreach (var name in chosen)
            playlist.PlayNext([Get(name)]);
        var ahead = "";
        // The player can only be about a second ahead, so it never gets much further than the chosen tracks.
        for (var track = playlist.Current; ahead.Length <= chosen.Length && (track = playlist.Order.Next(track, false)) != null;)
            ahead += track.DisplayName;
        Assert.That(expected, Does.StartWith(ahead), "the player looks ahead");
        Assert.That(Play(), Is.EqualTo(expected), "one at a time");
        Assert.That(Names, Is.EqualTo("ABCDE"));
        Assert.That(playlist.Tracks.All(t => t.QueueNumber == null));
    }

    [Test]
    public void ChoosingATrackAgainTakesItOut()
    {
        Fill("ABCDE");
        playlist.Current = Get('A');
        playlist.PlayNext([Get('D'), Get('E')]);
        Assert.That((Get('D').QueueNumber, Get('E').QueueNumber), Is.EqualTo(((int?)1, (int?)2)));
        playlist.PlayNext([Get('D')]);
        Assert.That((Get('D').QueueNumber, Get('E').QueueNumber), Is.EqualTo(((int?)null, (int?)1)));
        playlist.Remove([Get('E')]);
        Assert.That(Play(), Is.EqualTo("BCD"));
    }

    [Test]
    public void ShufflingStillPlaysEverythingOnce()
    {
        const string all = "ABCDEFGH";
        Fill(all);
        playlist.IsShuffled = true;
        playlist.Current = playlist.Order.Next(null, false);
        var rest = PlayedAfter(playlist.Current);
        playlist.PlayNext([Get(rest[4])]);
        Assert.That(Play(), Is.EqualTo(rest[4] + rest.Remove(4, 1)));
    }

    [Test]
    public void LoopingOneCarriesOnAfterTheChosenTracks()
    {
        Fill("ABC");
        playlist.Current = Get('A');
        playlist.Loop = LoopMode.One;
        playlist.PlayNext([Get('C')]);
        playlist.Current = playlist.Order.Next(playlist.Current, false);
        Assert.That(playlist.Current, Is.SameAs(Get('C')));
        Assert.That(playlist.Order.Next(playlist.Current, false), Is.SameAs(Get('A')));
        Assert.That(playlist.Order.Next(playlist.Current, true), Is.SameAs(Get('B')));
        Assert.That(playlist.Order.Previous(playlist.Current), Is.SameAs(Get('A')));
    }

    [Test]
    public void TheListKeepsItsPlaceWhenThatIsRemovedDuringAChosenTrack()
    {
        Fill("ABCDE");
        playlist.Current = Get('B');
        playlist.PlayNext([Get('E')]);
        playlist.Current = Get('E');
        playlist.Remove([Get('B'), Get('E')]);
        Assert.That(Play(), Is.EqualTo("CD"));
    }

    [Test]
    public void ChosenTracksThatFailAreForgotten()
    {
        Fill("ABCD");
        playlist.Current = Get('A');
        playlist.PlayNext([Get('D'), Get('C')]);
        Get('D').Error = "Broken";
        playlist.Current = Get('C');
        Assert.That(Get('D').QueueNumber, Is.Null);
        Assert.That(playlist.Order.Next(playlist.Current, false), Is.SameAs(Get('B')));
    }

    /// <summary>Plays to the end, moving on as the player does.</summary>
    private string Play()
    {
        var played = "";
        while (playlist.Order.Next(playlist.Current, false) is { } next && played.Length < 50)
        {
            playlist.Current = next;
            played += next.DisplayName;
        }
        return played;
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
