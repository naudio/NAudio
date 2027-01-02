using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Midi;
using NAudio.Wave;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class GrooveExporterTests
{
    private const int SampleRate = 48000;
    private string path = "";

    [SetUp]
    public void SetUp() => path = Path.GetTempFileName();

    [TearDown]
    public void TearDown() => File.Delete(path);

    [TestCase(120, 10)]
    // Not a whole number of samples in a bar, so only the same bar has its hits on the same samples.
    [TestCase(97.3, 5)]
    public void AWavLoopIsOneBarThatCarriesOnIntoItself(double tempo, int bar)
    {
        var machine = CreateDemo(tempo);
        new GrooveExporter(machine).SaveWavLoop(path);
        var loop = ReadWav(out var format);
        Assert.That((format.SampleRate, format.BitsPerSample, format.Channels), Is.EqualTo((SampleRate, 24, 2)));
        var barFrames = SampleRate * 240 / tempo;
        Assert.That(loop.Length / 2, Is.EqualTo(barFrames).Within(1));

        // It should match a bar from the middle of a long performance, so the tails are all there.
        machine.VolumeDb = 0;
        machine.Read(new float[SampleRate * 2 * 3]);
        machine.Play();
        var live = new float[(int)Math.Ceiling((bar + 1) * barFrames) * 2 + 1000];
        machine.Read(live);
        var start = ((int)Math.Ceiling(bar * barFrames - 1e-6) + machine.LatencyFrames) * 2;
        // The reverb drifts a little, so it is never exactly the same twice.
        Assert.That(DifferenceDb(loop, live.AsSpan(start, loop.Length)), Is.LessThan(-20));
    }

    [Test]
    public void AWavLoopIgnoresTheVolumeKnobAndLeavesTheOriginalAlone()
    {
        var machine = CreateDemo(120);
        new GrooveExporter(machine).SaveWavLoop(path);
        var loud = ReadWav(out _).Max(Math.Abs);
        machine.VolumeDb = DrumMachine.SilentDb;
        new GrooveExporter(machine).SaveWavLoop(path);
        Assert.That(ReadWav(out _).Max(Math.Abs), Is.EqualTo(loud).Within(0.001).And.GreaterThan(0.3));
        Assert.That(machine.IsPlaying, Is.False);
        Assert.That(machine.HitCount(0), Is.Zero);
    }

    [Test]
    public void ASongPlaysEachUsedPatternOnceAndRingsOut()
    {
        var machine = CreateClicks();
        new GrooveExporter(machine).SaveWavSong(path);
        var song = ReadWav(out _);
        // Patterns A, C and H, each a bar of 96000 frames.
        Assert.That(Onsets(song), Is.EqualTo(new[] { 0, 96000 + 24000, 192000 + 48000 }));
        Assert.That(song.Length / 2, Is.EqualTo(288000));

        machine.Pads[2].DelaySend = 1;
        new GrooveExporter(machine).SaveWavSong(path);
        var withEchoes = ReadWav(out _);
        Assert.That(withEchoes.Length / 2, Is.GreaterThan(288000 + SampleRate));
        Assert.That(withEchoes[^2000..].Max(Math.Abs), Is.LessThan(0.01));
    }

    [Test]
    public void AMidiLoopHasTheNotesSwingAndTempo()
    {
        var machine = CreateClicks();
        machine.Tempo = 100;
        machine.Swing = 0.25;
        machine.Pattern.Clear();
        machine.Pattern.SetRow(0, "Xx.............x");
        machine.Pattern.SetRow(4, "....o");
        new GrooveExporter(machine).SaveMidiLoop(path);
        var file = new MidiFile(path, true);
        var notes = Notes(file);
        Assert.That(notes, Is.EqualTo(new[] { (0L, 36, 127), (300L, 36, 90), (960L, 40, 50), (3660L, 36, 90) }));
        Assert.That(file.DeltaTicksPerQuarterNote, Is.EqualTo(960));
        Assert.That(file.Events[0].OfType<TempoEvent>().Single().Tempo, Is.EqualTo(100).Within(0.001));
        Assert.That(file.Events[0].OfType<TimeSignatureEvent>().Single().TimeSignature, Is.EqualTo("4/4"));
        Assert.That(file.Events[0].OfType<NoteOnEvent>().Where(n => n.Velocity > 0).Select(n => n.Channel), Is.All.EqualTo(10));
        Assert.That(file.Events[0][^1].AbsoluteTime, Is.EqualTo(3840), "exactly a bar");
    }

    [Test]
    public void AMidiSongHasEveryUsedPatternInOrder()
    {
        var machine = CreateClicks();
        new GrooveExporter(machine).SaveMidiSong(path);
        Assert.That(Notes(new MidiFile(path, true)), Is.EqualTo(new[] { (0L, 36, 127), (3840L + 960, 37, 127), (7680L + 1920, 38, 127) }));
        machine.Pads[1].IsMuted = true;
        new GrooveExporter(machine).SaveMidiSong(path);
        Assert.That(Notes(new MidiFile(path, true)).Select(n => n.Note), Is.EqualTo(new[] { 36, 38 }));
        machine.Pads[1].IsSoloed = true;
        new GrooveExporter(machine).SaveMidiSong(path);
        Assert.That(Notes(new MidiFile(path, true)).Select(n => n.Note), Is.EqualTo(new[] { 37 }));
    }

    [Test]
    public void ShortPatternsMakeShortLoopsAndSongs()
    {
        var machine = CreateClicks();
        machine.Patterns[0].SetRow(3, "............x..."); // past the end
        machine.Patterns[0].Length = 12;
        machine.Patterns[2].Length = 7;
        new GrooveExporter(machine).SaveWavLoop(path);
        var loop = ReadWav(out _);
        Assert.That(loop.Length / 2, Is.EqualTo(72000));
        Assert.That(Onsets(loop), Is.EqualTo(new[] { 0 }));
        new GrooveExporter(machine).SaveWavSong(path);
        var song = ReadWav(out _);
        Assert.That(song.Length / 2, Is.EqualTo((12 + 7 + 16) * 6000));
        Assert.That(Onsets(song), Is.EqualTo(new[] { 0, 72000 + 24000, 72000 + 42000 + 48000 }));
    }

    [Test]
    public void AMidiSongChangesTimeSignatureWithTheLength()
    {
        var machine = CreateClicks();
        machine.Patterns[0].SetRow(3, "............x..."); // past the end
        machine.Patterns[0].Length = machine.Patterns[2].Length = 12;
        new GrooveExporter(machine).SaveMidiSong(path);
        var file = new MidiFile(path, true);
        Assert.That(Notes(file), Is.EqualTo(new[] { (0L, 36, 127), (2880L + 960, 37, 127), (5760L + 1920, 38, 127) }));
        Assert.That(file.Events[0].OfType<TimeSignatureEvent>().Select(t => (t.AbsoluteTime, t.TimeSignature)), Is.EqualTo(new[] { (0L, "6/8"), (5760L, "4/4") }));
        Assert.That(file.Events[0][^1].AbsoluteTime, Is.EqualTo(5760 + 3840));
    }

    [TestCase(3, "3/16")]
    [TestCase(4, "1/4")]
    [TestCase(6, "3/8")]
    [TestCase(8, "2/4")]
    [TestCase(10, "5/8")]
    [TestCase(11, "11/16")]
    [TestCase(14, "7/8")]
    public void MidiTimeSignaturesAreAsLongAsThePattern(int length, string expected)
    {
        var machine = CreateClicks();
        machine.Pattern.Length = length;
        new GrooveExporter(machine).SaveMidiLoop(path);
        var file = new MidiFile(path, true);
        Assert.That(file.Events[0].OfType<TimeSignatureEvent>().Single().TimeSignature, Is.EqualTo(expected));
        Assert.That(file.Events[0][^1].AbsoluteTime, Is.EqualTo(length * 240));
    }

    private static DrumMachine CreateDemo(double tempo)
    {
        var machine = new DrumMachine(DrumKit.CreatePads(), SampleRate) { Tempo = tempo, Swing = 0.2 };
        PresetPatterns.Demo[0].LoadInto(machine.Pattern);
        foreach (var effect in machine.Effects.All)
            effect.IsOn = true;
        return machine;
    }

    /// <summary>A machine with one short sound in each of patterns A, C and H.</summary>
    private static DrumMachine CreateClicks()
    {
        var machine = new DrumMachine([.. Enumerable.Range(0, 16).Select(i =>
            new DrumPad(i + 1, 36 + i, DrumSound.FromSamples("Click", SampleRate, [.. Enumerable.Repeat(0.5f, 200)])))], SampleRate);
        machine.Patterns[0].SetRow(0, "X...............");
        machine.Patterns[2].SetRow(1, "....X...........");
        machine.Patterns[7].SetRow(2, "........X.......");
        return machine;
    }

    private float[] ReadWav(out WaveFormat format)
    {
        using var reader = new WaveFileReader(path);
        format = reader.WaveFormat;
        var audio = new float[reader.SampleCount * 2];
        Assert.That(reader.ToSampleProvider().Read(audio), Is.EqualTo(audio.Length));
        return audio;
    }

    private static List<int> Onsets(float[] stereo) =>
        [.. Enumerable.Range(0, stereo.Length / 2).Where(i => Math.Abs(stereo[i * 2]) > 0.01 && (i == 0 || Math.Abs(stereo[i * 2 - 2]) <= 0.01))];

    private static List<(long Time, int Note, int Velocity)> Notes(MidiFile file) =>
        [.. file.Events[0].OfType<NoteOnEvent>().Where(n => n.Velocity > 0).Select(n => (n.AbsoluteTime, n.NoteNumber, n.Velocity))];

    private static double DifferenceDb(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double difference = 0, total = 0;
        for (var i = 0; i < a.Length; i++)
        {
            difference += (a[i] - b[i]) * (a[i] - b[i]);
            total += a[i] * a[i];
        }
        return 10 * Math.Log10(difference / total);
    }
}
