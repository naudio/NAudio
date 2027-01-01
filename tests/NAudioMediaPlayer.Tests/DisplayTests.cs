using System;
using System.IO;
using System.Linq;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class DisplayTests : IDisposable
{
    private const int Bars = 19;

    private static readonly byte[] Picture = [0xFF, 0xD8, 0xFF, 0, 0, 1, 2, 3];

    private readonly TestAudio files = new();

    public void Dispose() => files.Dispose();

    [Test]
    public void EachPitchLightsUpItsOwnBar()
    {
        var last = -1;
        foreach (var hz in new[] { 100, 400, 1600, 6400 })
        {
            var meter = new SpectrumMeter(Bars, TestAudio.Rate);
            meter.Update(Tone(hz, 0.5), 0.03);
            var levels = meter.Levels.ToArray();
            var highest = Array.IndexOf(levels, levels.Max());
            Assert.That(highest, Is.GreaterThan(last), $"{hz} Hz");
            Assert.That(levels[highest], Is.InRange(0.6, 1), $"{hz} Hz");
            last = highest;
        }
    }

    [Test]
    public void BarsFallThenPeaksAndThenItRests()
    {
        var meter = new SpectrumMeter(Bars, TestAudio.Rate);
        meter.Update(Tone(1000, 0.5), 0.03);
        var top = meter.Levels.ToArray().Max();
        var silence = new float[4096];
        Assert.That(meter.Update(silence, 0.2));
        Assert.That(meter.Levels.ToArray().Max(), Is.EqualTo(top - 0.36).Within(0.01));
        Assert.That(meter.Peaks.ToArray().Max(), Is.EqualTo(top), "hanging");
        for (var i = 0; i < 100; i++)
            meter.Update(silence, 0.03);
        Assert.That(meter.Peaks.ToArray(), Is.All.Zero);
        Assert.That(meter.Update(silence, 0.03), Is.False);
    }

    [TestCase("dark", "AC")]
    [TestCase("side dark", "A")]
    [TestCase("BEYONCE", "B")]
    [TestCase("moon", "AC")]
    [TestCase("", "ABC")]
    [TestCase("nothing", "")]
    public void FindsTracksFromAnyWords(string text, string expected)
    {
        Track[] tracks =
        [
            new(@"C:\1.mp3") { Title = "Dark Side", Artist = "Moon Band" },
            new(@"C:\2.mp3") { Title = "Beyoncé" },
            new(@"C:\moon.mp3") { Title = "Three", Album = "Darkness" },
        ];
        var found = TrackSearch.Find(tracks, text).Select(t => (char)('A' + Array.IndexOf(tracks, t)));
        Assert.That(string.Concat(found), Is.EqualTo(expected));
    }

    [TestCase(2, 0)]
    [TestCase(3, 0)]
    [TestCase(3, 1)]
    [TestCase(4, 1)]
    [TestCase(4, 3)]
    public void FindsThePictureInAnId3Tag(int version, byte encoding)
    {
        byte[] description = encoding == 1 ? [0xFF, 0xFE, (byte)'a', 0, 0, 0] : [(byte)'a', 0];
        byte[] type = version == 2 ? "JPG"u8.ToArray() : [.. "image/jpeg"u8, 0];
        byte[] frame = [encoding, .. type, 3, .. description, .. Picture];
        byte[] header = version == 2 ? [.. "PIC"u8, 0, 0, (byte)frame.Length] : [.. "APIC"u8, 0, 0, 0, (byte)frame.Length, 0, 0];
        byte[] tag = [.. "ID3"u8, (byte)version, 0, 0, 0, 0, 0, (byte)(header.Length + frame.Length), .. header, .. frame, 0, 0, 0, 0];
        Assert.That(TagReader.Read(new MemoryStream(tag), true)?.Picture, Is.EqualTo(Picture));
        Assert.That(TagReader.Read(new MemoryStream(tag)), Is.Null, "it wasn't asked for");
    }

    [Test]
    public void FindsThePictureInAFlacFile()
    {
        byte[] picture = [0, 0, 0, 3, 0, 0, 0, 10, .. "image/jpeg"u8, 0, 0, 0, 0, .. new byte[16], 0, 0, 0, (byte)Picture.Length, .. Picture];
        byte[] file = [.. "fLaC"u8, 0, 0, 0, 2, 9, 9, 0x86, 0, 0, (byte)picture.Length, .. picture];
        Assert.That(TagReader.Read(new MemoryStream(file), true)?.Picture, Is.EqualTo(Picture));
        // The rest of the file is missing.
        for (var length = 0; length < file.Length; length++)
            Assert.DoesNotThrow(() => TagReader.Read(new MemoryStream(file[..length]), true));
    }

    [Test]
    public void UsesAPictureFromTheFolderIfTheFileHasNone()
    {
        var track = files.MakeTrack("Album/a.wav", 10, _ => 0);
        Assert.That(CoverArt.Find(track.Path), Is.Null);
        File.WriteAllBytes(Path.Combine(files.Folder, "Album", "Folder.jpg"), Picture);
        Assert.That(CoverArt.Find(track.Path), Is.EqualTo(Picture));
    }

    private static float[] Tone(double hz, double level) =>
        [.. Enumerable.Range(0, 4096).Select(i => (float)(level * Math.Sin(2 * Math.PI * hz * (i / 2) / TestAudio.Rate)))];
}
