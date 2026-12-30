using System;
using System.Linq;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class TimelineTests : IDisposable
{
    private readonly TestProject files = new();

    public void Dispose() => files.Dispose();

    [TestCase(GridSize.Off, 30001, 30001)]
    [TestCase(GridSize.Beat, 30001, 24000)]
    [TestCase(GridSize.Beat, 36001, 48000)]
    [TestCase(GridSize.Bar, 40000, 72000)]
    [TestCase(GridSize.HalfBeat, 30001, 36000)]
    [TestCase(GridSize.QuarterBeat, 30001, 30000)]
    public void SnapsToTheNearestLine(GridSize size, long frame, long expected) =>
        Assert.That(new TimeGrid(48000, 120, 3).Snap(frame, size), Is.EqualTo(expected));

    [Test]
    public void BeatsDoNotDrift()
    {
        // 97.3 bpm has no whole number of frames in a beat.
        var grid = new TimeGrid(44100, 97.3, 4);
        for (var beat = 0; beat < 5000; beat++)
        {
            var frame = grid.Snap((long)(beat * 44100.0 * 60 / 97.3), GridSize.Beat);
            Assert.That(frame, Is.EqualTo(beat * 44100.0 * 60 / 97.3).Within(0.5001));
            Assert.That(grid.FormatBeat(frame), Is.EqualTo($"{beat / 4 + 1}.{beat % 4 + 1}"));
        }
        Assert.That(grid.FormatTime(44100 * 75 + 44100 / 2), Is.EqualTo("1:15.5"));
    }

    [Test]
    public void DraggingSnapsEdgesButNotFades()
    {
        var clip = new Clip("a.wav", 200000) { Start = 10000, Offset = 50000, Length = 100000, FadeIn = 1000, FadeOut = 2000 };
        var other = new Track("B");
        var project = Project.Create(48000).AddTrack(new Track("A") { Clips = [clip] }).AddTrack(other);

        Assert.That(Drag(ClipPart.Body, 9000), Is.EqualTo(clip with { Start = 24000 }));
        Assert.That(Drag(ClipPart.Start, 9000), Is.EqualTo(clip with { Start = 24000, Offset = 64000, Length = 86000 }));
        Assert.That(Drag(ClipPart.End, 9000), Is.EqualTo(clip with { Length = 110000 }));
        Assert.That(Drag(ClipPart.FadeIn, 777), Is.EqualTo(clip with { FadeIn = 1777 }));
        Assert.That(Drag(ClipPart.FadeOut, -777), Is.EqualTo(clip with { FadeOut = 2777 }));
        // One fade can't push the other back.
        Assert.That(Drag(ClipPart.FadeIn, 999999), Is.EqualTo(clip with { FadeIn = 98000 }));
        Assert.That(Drag(ClipPart.FadeOut, -999999), Is.EqualTo(clip with { FadeOut = 99000 }));

        var moved = project.DragClip(clip.Id, ClipPart.Body, 0, GridSize.Off, other.Id);
        Assert.That(moved.Tracks[1].Clips.Single(), Is.EqualTo(clip));

        Clip? Drag(ClipPart part, long by) => project.DragClip(clip.Id, part, by, GridSize.Beat).FindClip(clip.Id);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void PeaksHoldTheExtremes(int channels)
    {
        const int Frames = 100_003;
        var samples = files.WriteWav("a.wav", Frames, channels);
        var peaks = WaveformPeaks.Read(files.Path("a.wav"));
        foreach (var (from, length) in new[] { (0, 64), (6400, 64), (512, 512), (512 * 7, 512 * 3), (0, 65536), (0, Frames), (99_968, 64) })
        {
            // These are on the edges of stretches, so they are exact.
            var part = samples.AsSpan(from * channels, Math.Min(length, Frames - from) * channels).ToArray();
            Assert.That(peaks.Find(from, from + length), Is.EqualTo(new Peak(part.Min(), part.Max())), $"{from} + {length}");
        }
        var random = new Random(3);
        for (var i = 0; i < 500; i++)
        {
            var from = random.Next(Frames - 1);
            var to = random.Next(from + 1, Frames);
            var part = samples.AsSpan(from * channels, (to - from) * channels).ToArray();
            var peak = peaks.Find(from, to);
            Assert.That(peak.Low <= part.Min() && peak.High >= part.Max(), $"{from} to {to}");
        }
        Assert.That(peaks.Find(Frames + 100, Frames + 200), Is.EqualTo(default(Peak)));
    }

    [Test]
    public void AShortSoundShowsWhenZoomedRightOut()
    {
        files.WriteWav("click.wav", 1_000_000, sample: (i, _) => i == 654_321 ? 0.9f : 0);
        Assert.That(WaveformPeaks.Read(files.Path("click.wav")).Find(0, 1_000_000).High, Is.EqualTo(0.9f));
    }
}
