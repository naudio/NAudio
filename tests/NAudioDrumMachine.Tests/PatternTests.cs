using System;
using System.Collections.Generic;
using System.Linq;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class PatternTests
{
    private const int SampleRate = 48000;
    private const int FramesPerBar = SampleRate * 2; // at 120 BPM

    [TestCase(480)]
    [TestCase(19200)] // several blocks, and most of a bar
    public void SwitchingWaitsForTheNextBar(int buffer)
    {
        var machine = Create();
        machine.Patterns[0].SetRow(0, "X...X...X...X...");
        machine.Patterns[1].SetRow(1, "X.......X.......");
        machine.Play();
        var hits = new List<(int Pad, int Frame)>();
        for (var frame = 0; frame < FramesPerBar * 3; frame += buffer)
        {
            if (frame >= FramesPerBar / 2)
                machine.SelectedPattern = 1;
            var before = (machine.HitCount(0), machine.HitCount(1));
            machine.Read(new float[buffer * 2]);
            Assert.That(machine.PlayingPattern, Is.EqualTo(frame + buffer <= FramesPerBar ? 0 : 1));
            hits.AddRange(Enumerable.Repeat((0, frame), machine.HitCount(0) - before.Item1));
            hits.AddRange(Enumerable.Repeat((1, frame), machine.HitCount(1) - before.Item2));
        }
        Assert.That(hits.Where(h => h.Pad == 0).Select(h => h.Frame).ToList(), Has.Count.EqualTo(4).And.All.LessThan(FramesPerBar));
        Assert.That(hits.Where(h => h.Pad == 1).Select(h => h.Frame).ToList(), Has.Count.EqualTo(4).And.All.GreaterThan(FramesPerBar - buffer));
    }

    [Test]
    public void PlayStartsWithTheSelectedPattern()
    {
        var machine = Create();
        machine.Patterns[5].SetRow(2, "X");
        Assert.That(machine.PlayingPattern, Is.EqualTo(-1));
        machine.SelectedPattern = 5;
        machine.Play();
        machine.Read(new float[960]);
        Assert.That(machine.PlayingPattern, Is.EqualTo(5));
        Assert.That(machine.HitCount(2), Is.EqualTo(1));
        machine.Stop();
        machine.Read(new float[960]);
        Assert.That(machine.PlayingPattern, Is.EqualTo(-1));
    }

    [Test]
    public void PresetsAreWellFormed()
    {
        Assert.That(PresetPatterns.All.Select(p => p.Name), Is.Unique);
        foreach (var preset in PresetPatterns.All)
        {
            Assert.That(preset.Tempo, Is.InRange(40, 240), preset.Name);
            Assert.That(preset.Swing, Is.InRange(0, 0.6), preset.Name);
            Assert.That(preset.Rows.Select(r => r.Pad), Is.Unique, preset.Name);
            foreach (var (_, hits) in preset.Rows)
                Assert.That(hits, Does.Match($"^[xXo.]{{{preset.Length}}}$"), preset.Name);
            Assert.That(preset.Length, Is.InRange(1, 16), preset.Name);
        }
    }

    [Test]
    public void LoadingAPresetReplacesThePattern()
    {
        var pattern = new DrumPattern();
        Assert.That(pattern.IsEmpty);
        pattern[15, 3] = 90;
        PresetPatterns.All.Single(p => p.Name == "House").LoadInto(pattern);
        Assert.That(pattern.IsEmpty, Is.False);
        Assert.That(pattern[15, 3], Is.Zero);
        Assert.That(pattern[0, 0], Is.EqualTo(DrumPattern.Accent));
        var copy = new DrumPattern();
        copy.Load(pattern.ToArray());
        Assert.That(copy.ToArray(), Is.EqualTo(pattern.ToArray()));
        Assert.Throws<ArgumentException>(() => copy.Load(new byte[5]));
    }

    [Test]
    public void HitsPastTheEndAreKeptButNotHeard()
    {
        var pattern = new DrumPattern();
        pattern.SetRow(3, "............X...");
        Assert.That(pattern.IsEmpty, Is.False);
        pattern.Length = 12;
        Assert.That(pattern.IsEmpty);
        Assert.That(pattern[3, 12], Is.EqualTo(DrumPattern.Accent));
        pattern.Length = 99;
        Assert.That((pattern.Length, pattern.IsEmpty), Is.EqualTo((16, false)));
        pattern.Length = 0;
        Assert.That(pattern.Length, Is.EqualTo(1));
    }

    [Test]
    public void PatternsOfDifferentLengthsFollowOnFromEachOther()
    {
        var machine = Create();
        machine.Patterns[0].SetRow(0, "X...........X..."); // the second is past the end
        machine.Patterns[0].Length = 12;
        machine.Patterns[1].SetRow(1, "X");
        machine.Patterns[1].Length = 5;
        machine.Play();
        var hits = new List<(int Pad, int Step)>();
        const int framesPerStep = FramesPerBar / 16;
        for (var step = 0; step < 39; step++)
        {
            // Chosen in the middle of the second time round.
            if (step == 15)
                machine.SelectedPattern = 1;
            var before = (machine.HitCount(0), machine.HitCount(1));
            machine.Read(new float[framesPerStep * 2]);
            hits.AddRange(Enumerable.Repeat((0, step), machine.HitCount(0) - before.Item1));
            hits.AddRange(Enumerable.Repeat((1, step), machine.HitCount(1) - before.Item2));
        }
        Assert.That(hits, Is.EqualTo(new[] { (0, 0), (0, 12), (1, 24), (1, 29), (1, 34) }));
    }

    [Test]
    public void LoadingAPresetOrCopyingSetsTheLength()
    {
        var pattern = new DrumPattern();
        PresetPatterns.All.Single(p => p.Name == "6/8 ballad").LoadInto(pattern);
        Assert.That(pattern.Length, Is.EqualTo(12));
        var copy = new DrumPattern();
        copy.CopyFrom(pattern);
        Assert.That((copy.Length, copy.ToArray()), Is.EqualTo((12, pattern.ToArray())));
        PresetPatterns.All.Single(p => p.Name == "House").LoadInto(pattern);
        Assert.That(pattern.Length, Is.EqualTo(16));
    }

    private static DrumMachine Create() => new(
        [.. Enumerable.Range(0, 16).Select(i => new DrumPad(i + 1, 36 + i, DrumSound.FromSamples("Test", SampleRate, new float[100])))], SampleRate);
}
