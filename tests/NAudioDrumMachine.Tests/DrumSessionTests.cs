using System;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class DrumSessionTests
{
    private string folder = "";

    [SetUp]
    public void SetUp() => folder = Directory.CreateTempSubdirectory().FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(folder, true);

    [Test]
    public void EverythingIsRestored()
    {
        var sound = Path.Combine(folder, "blip.wav");
        using (var writer = new WaveFileWriter(sound, WaveFormat.CreateIeeeFloatWaveFormat(48000, 1)))
            writer.WriteSamples(Enumerable.Repeat(0.5f, 1000).ToArray(), 0, 1000);
        var machine = Create();
        machine.Tempo = 133;
        machine.Swing = 0.25;
        machine.VolumeDb = -7;
        machine.SelectedPattern = 3;
        machine.Pattern[15, 15] = 101;
        machine.Patterns[3].Length = 12;
        machine.Patterns[6].Length = 7;
        var pad = machine.Pads[4];
        pad.Sound = DrumSound.Load(sound);
        pad.CustomName = "Beep";
        (pad.PitchSemitones, pad.AttackSeconds, pad.DecaySeconds, pad.LowCut) = (3, 0.1f, 0.4f, 150);
        (pad.HighCut, pad.LevelDb, pad.Pan, pad.ChokeGroup) = (9000, -4, 0.3f, 3);
        (pad.ReverbSend, pad.DelaySend, pad.IsMuted, pad.IsSoloed) = (0.6f, 0.7f, true, true);
        machine.Effects.Delay.Parameters[0].Value = 2;
        machine.Effects.Master[0].Parameters[1].Value = -5;
        machine.Effects.Master[0].IsOn = true;

        var path = Path.Combine(folder, "new", "session.json");
        DrumSession.Capture(machine, "keys", "My kit").Save(path);
        var restored = Create();
        var session = DrumSession.Load(path)!;
        Assert.That(session.ApplyTo(restored), Is.Empty);

        Assert.That(session.MidiInput, Is.EqualTo("keys"));
        Assert.That((restored.Tempo, restored.Swing, restored.VolumeDb), Is.EqualTo((133.0, 0.25, -7f)));
        Assert.That(session.KitName, Is.EqualTo("My kit"));
        Assert.That(restored.SelectedPattern, Is.EqualTo(3));
        Assert.That(restored.Patterns[3][15, 15], Is.EqualTo(101));
        Assert.That(restored.Patterns.Select(p => p.Length), Is.EqualTo(new[] { 16, 16, 16, 12, 16, 16, 7, 16 }));
        restored.Patterns[3].Length = 16;
        Assert.That(restored.Patterns.Count(p => p.IsEmpty), Is.EqualTo(7));
        Assert.That(restored.Pads[4].Sound.Name, Is.EqualTo("blip"));
        var again = DrumSession.Capture(restored, "keys");
        Assert.That(again.Pads, Is.EqualTo(session.Pads));
        Assert.That(again.Pads[4], Is.EqualTo(new PadSettings(sound, 3, 0.1f, 0.4f, 150, 9000, -4, 0.3f, 3, 0.6f, 0.7f, true, true, "Beep")));
        foreach (var (before, after) in machine.Effects.All.Zip(restored.Effects.All))
        {
            Assert.That(after.IsOn, Is.EqualTo(before.IsOn), before.Name);
            Assert.That(after.Parameters.Select(p => p.Value), Is.EqualTo(before.Parameters.Select(p => p.Value)), before.Name);
        }
        Assert.That(restored.Effects.Delay.Parameters[0].Value, Is.EqualTo(2));
    }

    [Test]
    public void AMissingSoundIsReportedAndThePadKeepsItsOwn()
    {
        var machine = Create();
        var session = DrumSession.Capture(machine, null);
        var pads = session.Pads.ToArray();
        pads[2] = pads[2] with { File = Path.Combine(folder, "gone.wav") };
        Assert.That((session with { Pads = pads }).ApplyTo(machine), Is.EqualTo(new[] { pads[2].File }));
        Assert.That(machine.Pads[2].Sound, Is.SameAs(machine.Pads[2].DefaultSound));
    }

    [Test]
    public void ASessionFromAnOlderVersionStillLoads()
    {
        var path = Path.Combine(folder, "session.json");
        DrumSession.Capture(Create(), null).Save(path);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json.Remove("Effects");
        json.Remove("Patterns");
        json.Remove("Lengths");
        json.Remove("SelectedPattern");
        var steps = new byte[256];
        steps[17] = 99;
        json["Pattern"] = Convert.ToBase64String(steps);
        foreach (var pad in json["Pads"]!.AsArray())
            pad!.AsObject().Remove("ReverbSend");
        File.WriteAllText(path, json.ToJsonString());
        var machine = Create();
        Assert.That(DrumSession.Load(path)!.ApplyTo(machine), Is.Empty);
        Assert.That(machine.Pads[2].ReverbSend, Is.Zero);
        Assert.That(machine.Patterns[0][1, 1], Is.EqualTo(99));
        Assert.That(machine.Patterns.Select(p => p.Length), Is.All.EqualTo(16));
        Assert.That(machine.Effects.Reverb.IsOn);
    }

    [TestCase("")]
    [TestCase("null")]
    [TestCase("{}")]
    [TestCase("not json")]
    [TestCase("""{"Tempo":120,"Pads":[],"Pattern":"AAAA"}""")]
    public void ABadFileIsIgnored(string contents)
    {
        var path = Path.Combine(folder, "session.json");
        File.WriteAllText(path, contents);
        Assert.That(DrumSession.Load(path), Is.Null);
    }

    [Test]
    public void ResettingAPadRestoresItsChokeGroup()
    {
        var pad = new DrumPad(1, 36, DrumSynth.Rim(), chokeGroup: 2) { ChokeGroup = 0, LowCut = 500, Pan = 1 };
        pad.ResetControls();
        Assert.That((pad.ChokeGroup, pad.LowCut, pad.Pan), Is.EqualTo((2, DrumPad.LowestCutoff, 0f)));
    }

    private static DrumMachine Create() => new(DrumKit.CreatePads(), 48000);
}
