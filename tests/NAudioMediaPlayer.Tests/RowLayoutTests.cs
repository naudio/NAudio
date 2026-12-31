using System.Collections.Generic;
using System.Linq;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
public class RowLayoutTests
{
    private static Track Make(string artist, string title, string? album, int? number = null, int? disc = null, string? by = null) =>
        new($@"C:\Music\{title}.mp3") { Artist = artist, Title = title, Album = album, Number = number, Disc = disc, AlbumArtist = by, HasTags = true };

    /// <summary>What each row shows, with any detail after a bar.</summary>
    private static string[] Show(RowStyle style, params Track[] tracks)
    {
        var layout = RowLayout.Choose(style, tracks, true)!;
        foreach (var track in tracks)
            track.Layout = layout;
        return [.. tracks.Select(t => t.RowDetail == null ? t.RowText : $"{t.RowText}|{t.RowDetail}")];
    }

    [Test]
    public void AnAlbumHasTrackNumbers() => Assert.That(
        Show(RowStyle.Automatic, Make("A", "One", "X", 1), Make("a", "Ten", "x", 10), Make("A", "Bonus", "X")),
        Is.EqualTo(new[] { "\u20071. One", "10. Ten", "Bonus" }));

    [Test]
    public void AnAlbumBySeveralArtistsHasThemToo() => Assert.That(
        Show(RowStyle.Automatic, Make("A", "One", "X", 1), Make("B", "Two", "X", 2)), Is.EqualTo(new[] { "1. A - One", "2. B - Two" }));

    [Test]
    public void SeveralDiscsAreNumbered() => Assert.That(
        Show(RowStyle.Automatic, Make("A", "One", "X", 1, 1), Make("A", "Two", "X", 1, 2)), Is.EqualTo(new[] { "1-01. One", "2-01. Two" }));

    [Test]
    public void AMixtureHasAlbums() => Assert.That(
        Show(RowStyle.Automatic, Make("A", "One", "X", 1), Make("B", "Two", "Y", 1), Make("C", "Three", null)),
        Is.EqualTo(new[] { "A - One|X", "B - Two|Y", "C - Three" }));

    [Test]
    public void AlbumsWithTheSameNameAreAMixture()
    {
        string[] expected = ["A - One|Hits", "B - Two|Hits"];
        Assert.That(Show(RowStyle.Automatic, Make("A", "One", "Hits", 1), Make("B", "Two", "Hits", 1)), Is.EqualTo(expected));
        Assert.That(Show(RowStyle.Automatic, Make("A", "One", "Hits", 1, by: "A"), Make("B", "Two", "Hits", 2, by: "B")), Is.EqualTo(expected));
    }

    [Test]
    public void TracksWithoutTagsDoNotCount()
    {
        // One has a name from a playlist, which has the artist in it already.
        Track[] tracks = [Make("A", "One", "X", 1), Make("A", "Two", "X", 2), new(@"C:\03 Cloud.mp3"), new(@"C:\4.mp3") { Title = "A - Four" }];
        Assert.That(Show(RowStyle.Automatic, tracks), Is.EqualTo(new[] { "1. One", "2. Two", "03 Cloud", "A - Four" }));
        // Then one is downloaded, and isn't from the same album.
        (tracks[2].Title, tracks[2].Album, tracks[2].HasTags) = ("Three", "Y", true);
        Assert.That(Show(RowStyle.Automatic, tracks), Is.EqualTo(new[] { "A - One|X", "A - Two|X", "Three|Y", "A - Four" }));
    }

    [Test]
    public void WaitsToSeeWhetherItIsAnAlbum()
    {
        List<Track> tracks = [Make("A", "One", "X", 1), Make("A", "Two", "X", 2)];
        Assert.That(RowLayout.Choose(RowStyle.Automatic, tracks, false), Is.Null);
        tracks.Add(Make("A", "Three", "Y", 1));
        Assert.That(RowLayout.Choose(RowStyle.Automatic, tracks, false)?.Style, Is.EqualTo(RowStyle.ArtistTitleAndAlbum), "It can't be one any more");
    }

    [TestCase(RowStyle.ArtistAndTitle, "A - One")]
    [TestCase(RowStyle.ArtistTitleAndAlbum, "A - One|X")]
    [TestCase(RowStyle.TrackNumberAndTitle, "5. One")]
    [TestCase(RowStyle.FileName, "One")]
    public void CanBeChosen(RowStyle style, string expected)
    {
        Assert.That(Show(style, Make("A", "One", "X", 5), Make("B", "Two", "Y", 6))[0], Is.EqualTo(expected));
        Assert.That(Show(style), Is.Empty);
    }

    [Test]
    public void RowsChangeWhenTheDetailsAreFound()
    {
        var track = new Track(TestAudio.TestFile("sweep.m4a")) { Layout = new RowLayout(RowStyle.TrackNumberAndTitle) };
        var changed = new List<string?>();
        track.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.That(track.RowText, Is.EqualTo("sweep"));
        TrackScanner.Scan(track);
        Assert.That(track.RowText, Is.EqualTo("3. Größe"));
        Assert.That(changed, Does.Contain(nameof(Track.RowText)));
    }
}
