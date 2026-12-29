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
        machine.Pattern[15, 15] = 101;
        var pad = machine.Pads[4];
        pad.Sound = DrumSound.Load(sound);
        (pad.PitchSemitones, pad.AttackSeconds, pad.DecaySeconds, pad.LowCut) = (3, 0.1f, 0.4f, 150);
        (pad.HighCut, pad.LevelDb, pad.Pan, pad.ChokeGroup) = (9000, -4, 0.3f, 3);

        var path = Path.Combine(folder, "new", "session.json");
        DrumSession.Capture(machine, "keys").Save(path);
        var restored = Create();
        var session = DrumSession.Load(path)!;
        Assert.That(session.ApplyTo(restored), Is.Empty);

        Assert.That(session.MidiInput, Is.EqualTo("keys"));
        Assert.That((restored.Tempo, restored.Swing, restored.VolumeDb), Is.EqualTo((133.0, 0.25, -7f)));
        Assert.That(restored.Pattern[15, 15], Is.EqualTo(101));
        Assert.That(restored.Pattern[0, 0], Is.Zero);
        Assert.That(restored.Pads[4].Sound.Name, Is.EqualTo("blip"));
        var again = DrumSession.Capture(restored, "keys");
        Assert.That(again.Pads, Is.EqualTo(session.Pads));
        Assert.That(again.Pads[4], Is.EqualTo(new PadSettings(sound, 3, 0.1f, 0.4f, 150, 9000, -4, 0.3f, 3)));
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
