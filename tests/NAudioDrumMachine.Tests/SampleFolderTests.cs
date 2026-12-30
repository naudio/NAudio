using System;
using System.IO;
using System.Linq;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class SampleFolderTests
{
    private string folder = "";

    [SetUp]
    public void SetUp()
    {
        folder = Directory.CreateTempSubdirectory().FullName;
        foreach (var name in new[] { "Kick 10.wav", "kick 2.WAV", "Kick 1.wav", "Snare.mp3", "notes.txt", "Kick 2.png" })
            File.WriteAllText(Path.Combine(folder, name), "");
        Directory.CreateDirectory(Path.Combine(folder, "Folder.wav"));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(folder, true);

    [TestCase("kick 2.WAV", true, "Kick 10.wav 3,Snare.mp3 4,Kick 1.wav 1")]
    [TestCase("kick 2.WAV", false, "Kick 1.wav 1,Snare.mp3 4,Kick 10.wav 3")]
    [TestCase("Snare.mp3", true, "Kick 1.wav 1,kick 2.WAV 2,Kick 10.wav 3")]
    [TestCase("Kick 5.wav", true, "Kick 10.wav 3,Snare.mp3 4,Kick 1.wav 1,kick 2.WAV 2")] // since deleted
    [TestCase("Kick 5.wav", false, "kick 2.WAV 2,Kick 1.wav 1,Snare.mp3 4,Kick 10.wav 3")]
    public void GoesRoundTheFolderInOrder(string from, bool forwards, string expected)
    {
        var others = SampleFolder.GetOthers(Path.Combine(folder, from), forwards);
        Assert.That(string.Join(",", others.Select(s => $"{Path.GetFileName(s.Path)} {s.Number}")), Is.EqualTo(expected));
        Assert.That(others.Select(s => s.Count), Is.All.EqualTo(4));
    }

    [Test]
    public void AnAuditionCutsOffTheOneBefore()
    {
        var pads = DrumKit.CreatePads();
        var machine = new DrumMachine(pads, 48000);
        float[] steady = [.. Enumerable.Repeat(0.2f, 48000)];
        pads[0].Sound = DrumSound.FromSamples("Long", 48000, steady);
        var one = LevelAfter(() => machine.Audition(0));
        Assert.That(one, Is.GreaterThan(0.01));
        Assert.That(LevelAfter(() => machine.Audition(0)), Is.EqualTo(one).Within(one * 0.01));
        Assert.That(LevelAfter(() => machine.Hit(0, DrumPattern.NormalHit)), Is.EqualTo(one * 2).Within(one * 0.05), "a hit adds to it");

        float LevelAfter(Action play)
        {
            play();
            var audio = new float[9600];
            machine.Read(audio);
            return Math.Abs(audio[^2]);
        }
    }
}
