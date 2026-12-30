using System;
using System.Linq;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
public class ProjectEditTests
{
    private static readonly Clip Part = new("a.wav", 1000) { Start = 500, Offset = 100, Length = 600, FadeIn = 50, FadeOut = 80 };

    private Track track = null!;
    private Project project = null!;

    [SetUp]
    public void SetUp()
    {
        track = new Track("Guitar") { Clips = [Part] };
        project = Project.Create(48000).AddTrack(track);
    }

    [TestCase(700, 700, 300, 400)]
    [TestCase(0, 400, 0, 700)] // back to the start of the file
    [TestCase(5000, 1099, 699, 1)]
    public void TrimmingTheStartKeepsTheSoundInPlace(long to, long start, long offset, long length)
    {
        var clip = Only(project.TrimStart(Part.Id, to));
        Assert.That((clip.Start, clip.Offset, clip.Length), Is.EqualTo((start, offset, length)));
        Assert.That(clip.FadeIn + clip.FadeOut, Is.LessThanOrEqualTo(clip.Length));
    }

    [Test]
    public void ClipsCanBeRenamed()
    {
        var clip = new Clip("Audio/take 1.wav", 100);
        var project = Project.Create(48000).AddTrack(new Track("A") { Clips = [clip] });
        Assert.That(clip.DisplayName, Is.EqualTo("take 1"));
        Assert.That(project.RenameClip(clip.Id, "take 1 "), Is.SameAs(project));
        var renamed = project.RenameClip(clip.Id, " Chorus ");
        Assert.That((renamed.FindClip(clip.Id)!.DisplayName, renamed.FindClip(clip.Id)!.File), Is.EqualTo(("Chorus", "Audio/take 1.wav")));
        Assert.That(renamed.SplitClip(clip.Id, 50).DuplicateClip(clip.Id).Tracks[0].Clips.Select(c => c.DisplayName), Is.All.EqualTo("Chorus"));
        Assert.That(renamed.RenameClip(clip.Id, " ").FindClip(clip.Id)!.DisplayName, Is.EqualTo("take 1"));
    }

    [Test]
    public void TrimmingTheStartStopsAtTheStartOfTheTimeline()
    {
        var early = project.MoveClip(Part.Id, 30).TrimStart(Part.Id, -500);
        Assert.That((Only(early).Start, Only(early).Offset), Is.EqualTo((0, 70)));
    }

    [TestCase(800, 300)]
    [TestCase(9999, 900)] // the end of the file
    [TestCase(0, 1)]
    public void TrimmingTheEndStaysInTheFile(long to, long length) =>
        Assert.That(Only(project.TrimEnd(Part.Id, to)).Length, Is.EqualTo(length));

    [Test]
    public void SplittingMakesTwoClipsThatMeet()
    {
        var clips = project.SplitClip(Part.Id, 800).Tracks[0].Clips;
        Assert.That(clips, Has.Length.EqualTo(2));
        Assert.That((clips[0].Id, clips[0].Start, clips[0].Offset, clips[0].Length, clips[0].FadeIn, clips[0].FadeOut), Is.EqualTo((Part.Id, 500L, 100L, 300L, 50L, 0L)));
        Assert.That((clips[1].Start, clips[1].Offset, clips[1].Length, clips[1].FadeIn, clips[1].FadeOut), Is.EqualTo((800L, 400L, 300L, 0L, 80L)));
        Assert.That(clips[1].Id, Is.Not.EqualTo(Part.Id));
        foreach (var outside in new long[] { 500, 1100, 0 })
            Assert.That(project.SplitClip(Part.Id, outside), Is.SameAs(project));
    }

    [Test]
    public void ClipsMoveBetweenTracks()
    {
        var other = new Track("Bass");
        var moved = project.AddTrack(other).MoveClip(Part.Id, -20, other.Id);
        Assert.That(moved.Tracks[0].Clips, Is.Empty);
        Assert.That(moved.Tracks[1].Clips.Single(), Is.EqualTo(Part with { Start = 0 }));
        Assert.That(Only(project.MoveClip(Part.Id, 900, Guid.NewGuid())).Start, Is.EqualTo(900), "a track that isn't there");
    }

    [Test]
    public void ADuplicateFollowsTheOriginal()
    {
        var clips = project.DuplicateClip(Part.Id).Tracks[0].Clips;
        Assert.That((clips[1].Start, clips[1].Length, clips[1].Id == Part.Id), Is.EqualTo((1100L, 600L, false)));
    }

    [Test]
    public void ACopyLeavesTheOriginalAndSharesItsFile()
    {
        var other = new Track("Other");
        var both = project.AddTrack(other);
        var id = Guid.NewGuid();
        var copied = both.DragClip(Part.Id, ClipPart.Body, 24100, GridSize.Beat, track.Id, id);
        Assert.That(copied.Tracks[0].Clips, Is.EqualTo(new[] { Part, Part with { Id = id, Start = 24000 } }));
        Assert.That(both.DragClip(Part.Id, ClipPart.Body, 0, GridSize.Off, track.Id, id), Is.SameAs(both), "it would be on top");
        var across = both.DragClip(Part.Id, ClipPart.Body, 0, GridSize.Off, other.Id, id);
        Assert.That((across.Tracks[0].Clips.Single(), across.Tracks[1].Clips.Single()), Is.EqualTo((Part, Part with { Id = id })));
        Assert.That(both.CopyClip(Part.Id, id, -5, Guid.NewGuid()).FindClip(id)!.Start, Is.Zero);
    }

    [TestCase(RepeatStep.Beat, 7)]
    [TestCase(RepeatStep.TwoBeats, 3)]
    [TestCase(RepeatStep.Bar, 1)]
    [TestCase(RepeatStep.TwoBars, 0)]
    public void RepeatsFillUpToTheEnd(RepeatStep step, int copies)
    {
        // Neither a beat nor a bar is a whole number of frames.
        var uneven = project.MoveClip(Part.Id, 0) with { Tempo = 97.3 };
        var time = new TimeGrid(uneven);
        var end = (long)Math.Round(time.FramesPerBar * 2);
        var repeated = uneven.RepeatClip(Part.Id, step, 0, end);
        var clips = repeated.Tracks[0].Clips;
        Assert.That(clips, Has.Length.EqualTo(copies + 1));
        Assert.That(clips.Select(c => c.Start), Is.EqualTo(clips.Select(c => time.Snap(c.Start, GridSize.Beat))));
        Assert.That(clips.Select(c => c.Id).Distinct().Count(), Is.EqualTo(clips.Length));
        Assert.That(repeated.RepeatClip(Part.Id, step, 0, end), Is.SameAs(repeated), "they are all there already");
        // Only the ones in between are new.
        Assert.That(repeated.RepeatClip(Part.Id, RepeatStep.Beat, 0, end).Tracks[0].Clips, Has.Length.EqualTo(8));
    }

    [Test]
    public void RepeatsOnlyFillTheRange()
    {
        var snare = project.MoveClip(Part.Id, 24000);
        Assert.That(snare.RepeatClip(Part.Id, RepeatStep.TwoBeats, 96000, 192000).Tracks[0].Clips.Select(c => c.Start), Is.EqualTo(new long[] { 24000, 120000, 168000 }));
        Assert.That(snare.RepeatClip(Part.Id, RepeatStep.Beat, 0, 24000), Is.SameAs(snare), "the range is before it");
    }

    [TestCase(24000, GridSize.Beat, 24000)]
    [TestCase(24002, GridSize.Beat, 24000)]
    [TestCase(24003, GridSize.Beat, 48000)]
    [TestCase(30000, GridSize.Bar, 96000)]
    [TestCase(30001, GridSize.Off, 30001)]
    public void SnappingForwardFindsTheNextStep(long frame, GridSize size, long expected) =>
        Assert.That(new TimeGrid(48000, 120, 4).SnapForward(frame, size), Is.EqualTo(expected));

    [Test]
    public void FadesCannotOverlap()
    {
        var clip = Only(project.SetFades(Part.Id, 400, 900));
        Assert.That((clip.FadeIn, clip.FadeOut), Is.EqualTo((400, 200)));
    }

    [Test]
    public void EditingAClipThatHasGoneDoesNothing()
    {
        var gone = Guid.NewGuid();
        foreach (var edited in new[] { project.MoveClip(gone, 5), project.TrimEnd(gone, 5), project.RemoveClip(gone), project.ChangeTrack(gone, t => t with { Pan = 1 }) })
            Assert.That(edited, Is.SameAs(project));
    }

    [Test]
    public void UndoGoesBackAndForward()
    {
        var history = new UndoHistory(project);
        var changes = 0;
        history.Changed += () => changes++;
        history.Do("Move clip", p => p.MoveClip(Part.Id, 0));
        var moved = history.Current;
        history.Do("Delete clip", p => p.RemoveClip(Part.Id));
        Assert.That((history.UndoName, history.RedoName, changes), Is.EqualTo(("Delete clip", (string?)null, 2)));

        history.Undo();
        Assert.That(history.Current, Is.SameAs(moved));
        history.Undo();
        Assert.That(history.Current, Is.SameAs(project));
        Assert.That((history.UndoName, history.RedoName), Is.EqualTo(((string?)null, "Move clip")));
        history.Undo();
        history.Redo();
        Assert.That(history.Current, Is.SameAs(moved));

        history.Do("Split clip", p => p.SplitClip(Part.Id, 300));
        Assert.That(history.RedoName, Is.Null, "a new edit replaces what was undone");
    }

    [Test]
    public void ADragIsOneStep()
    {
        var history = new UndoHistory(project);
        for (var x = 501; x <= 550; x++)
            history.Preview(p => p.MoveClip(Part.Id, x));
        history.Commit("Move clip");
        Assert.That(Only(history.Current).Start, Is.EqualTo(550));
        history.Undo();
        Assert.That(history.Current, Is.SameAs(project));
        Assert.That(history.UndoName, Is.Null);

        history.Preview(p => p.MoveClip(Part.Id, 9));
        history.Cancel();
        history.Preview(p => p.MoveClip(Part.Id, 9));
        history.Preview(p => p.MoveClip(Part.Id, Part.Start)); // dragged back to where it was
        history.Commit("Move clip");
        Assert.That(history.Current, Is.EqualTo(project));
        Assert.That((history.UndoName, history.RedoName), Is.EqualTo(((string?)null, "Move clip")), "nothing happened, so what was undone is still there");
    }

    private static Clip Only(Project project) => project.Tracks.SelectMany(t => t.Clips).Single();
}
