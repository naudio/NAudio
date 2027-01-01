using System.Linq;
using NAudioMediaPlayer.Docking;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
public class DockingTests
{
    private static readonly Area Screen = new(0, 0, 1920, 1040);
    private static readonly Area Main = new(500, 300, 400, 200);

    [TestCase(505, 508, 500, 500, Description = "Below, with the left edges in line")]
    [TestCase(700, 495, 700, 500, Description = "Below, part of the way along")]
    [TestCase(908, 292, 900, 300, Description = "To the right")]
    [TestCase(95, 400, 100, 400, Description = "To the left")]
    [TestCase(505, 700, 505, 700, Description = "Too far away")]
    [TestCase(8, 731, 0, 740, Description = "In the corner of the screen")]
    public void AWindowSnapsToWhatIsNear(double left, double top, double expectedLeft, double expectedTop)
    {
        var moving = new Area(left, top, 400, 300);
        var (x, y) = Snap.FindOffset([moving], [Main], [Screen]);
        Assert.That(moving.Offset(x, y), Is.EqualTo(new Area(expectedLeft, expectedTop, 400, 300)));
    }

    [Test]
    public void DockedWindowsSnapAsOne()
    {
        // The lower one reaches the bottom of the screen.
        var (x, y) = Snap.FindOffset([new(300, 535, 400, 200), new(300, 735, 400, 300)], [], [Screen]);
        Assert.That((x, y), Is.EqualTo((0.0, 5.0)));
    }

    [Test]
    public void AWindowOnAnotherScreenIsNotPulledBack()
    {
        var second = new Area(1920, 0, 1920, 1040);
        Assert.That(Snap.FindOffset([new(2500, 500, 400, 200)], [], [Screen, second]), Is.EqualTo((0.0, 0.0)));
        Assert.That(Snap.FindOffset([new(1925, 500, 400, 200)], [], [Screen, second]).X, Is.EqualTo(-5));
    }

    [Test]
    public void FindsWindowsThatAreDockedThroughOthers()
    {
        Area[] areas =
        [
            Main,
            new(900, 500, 400, 300), // only touches the corner of the first, but is next to the third
            new(500, 500, 400, 300),
            new(500, 810, 400, 100), // a gap
        ];
        Assert.That(Snap.FindDocked(areas, 0).Order(), Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(Snap.FindDocked(areas, 3), Is.EqualTo(new[] { 3 }));
        Assert.That(Snap.FindDocked(areas[..2], 0), Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void ResizingLinesUpWithTheWindowAbove()
    {
        var resized = Snap.Resize(new(500, 500, 393, 200), [Main], [Screen]);
        Assert.That(resized, Is.EqualTo(new Area(500, 500, 400, 200)));
        Assert.That(Snap.Resize(new(500, 500, 393, 535), [Main], [Screen]).Bottom, Is.EqualTo(1040));
    }

    [TestCase(300, 500, 500, Description = "Under the playlist")]
    [TestCase(500, 900, 300, Description = "The playlist reaches the bottom, so beside the player")]
    public void ANewWindowGoesWhereThereIsSpace(double playlistHeight, double left, double top)
    {
        var playlist = new Area(500, 500, 400, playlistHeight);
        top = left == 500 ? playlist.Bottom : top;
        Assert.That(Snap.FindSpace(Main, [playlist], 400, 200, [Screen]), Is.EqualTo(new Area(left, top, 400, 200)));
        Assert.That(Snap.FindSpace(Main, [], 400, 200, [Screen]), Is.EqualTo(new Area(500, 500, 400, 200)), "no playlist");
    }

    [TestCase(500, 300, true)]
    [TestCase(-350, 300, false, Description = "Only a sliver")]
    [TestCase(500, -30, false, Description = "The title is above the screen")]
    [TestCase(2500, 300, false, Description = "That screen has been unplugged")]
    public void KnowsWhenAWindowCannotBeReached(double left, double top, bool expected) =>
        Assert.That(Snap.IsReachable(new(left, top, 400, 200), [Screen]), Is.EqualTo(expected));
}
