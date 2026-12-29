using System.IO;
using NAudio.Wave;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class KitFileTests
{
    private string folder = "";
    private string kitPath = "";

    [SetUp]
    public void SetUp()
    {
        folder = Directory.CreateTempSubdirectory().FullName;
        kitPath = Path.Combine(folder, "My kit" + KitFile.Extension);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(folder, true);

    [Test]
    public void AKitRestoresTheSoundsAndSettings()
    {
        var pads = DrumKit.CreatePads();
        pads[3].Sound = LoadWav("mine");
        pads[3].PitchSemitones = -5;
        pads[3].ReverbSend = 0.9f;
        pads[0].DecaySeconds = 0.2f;
        pads[7].IsMuted = true;
        KitFile.Save(kitPath, pads);

        var others = DrumKit.CreatePads();
        others[1].Sound = LoadWav("other");
        others[2].IsSoloed = true;
        var kit = KitFile.Load(kitPath);
        kit.ApplyTo(others);

        Assert.That(kit.Missing, Is.Empty);
        Assert.That(others[3].Sound.Path, Is.EqualTo(Path.Combine(folder, "mine.wav")));
        Assert.That(others[3].Sound.Left.Data, Is.EqualTo(pads[3].Sound.Left.Data));
        Assert.That((others[3].PitchSemitones, others[3].ReverbSend, others[0].DecaySeconds), Is.EqualTo((-5f, 0.9f, 0.2f)));
        Assert.That(others[1].Sound, Is.SameAs(others[1].DefaultSound), "built in");
        Assert.That(others[7].IsMuted, Is.False, "muting isn't part of the kit");
        Assert.That(others[2].IsSoloed, "soloing isn't part of the kit");
    }

    [Test]
    public void AMissingSoundIsReportedAndTheRestStillLoads()
    {
        var pads = DrumKit.CreatePads();
        pads[3].Sound = LoadWav("lost");
        pads[4].Sound = LoadWav("kept");
        KitFile.Save(kitPath, pads);
        File.Delete(pads[3].Sound.Path!);

        var others = DrumKit.CreatePads();
        others[3].Sound = pads[4].Sound;
        var kit = KitFile.Load(kitPath);
        kit.ApplyTo(others);
        Assert.That(kit.Missing, Is.EqualTo(new[] { pads[3].Sound.Path }));
        Assert.That(others[3].Sound, Is.SameAs(others[3].DefaultSound));
        Assert.That(others[4].Sound.Name, Is.EqualTo("kept"));
    }

    [TestCase("")]
    [TestCase("{}")]
    [TestCase("""{"Pads":[null]}""")]
    [TestCase("nonsense")]
    public void OtherFilesAreRefused(string contents)
    {
        File.WriteAllText(kitPath, contents);
        Assert.Throws<InvalidDataException>(() => KitFile.Load(kitPath));
    }

    [Test]
    public void SettingsOutOfRangeAreBroughtBackIn()
    {
        var pad = DrumKit.CreatePads()[0];
        new PadSettings(null, 9999, -1, 99, -5, 1e9f, 500, 7, 99, 5, -5).ApplyTo(pad);
        Assert.That(PadSettings.Capture(pad), Is.EqualTo(new PadSettings(null, 24, 0, 4, 20, 20000, 12, 1, 4, 1, 0)));
    }

    private DrumSound LoadWav(string name)
    {
        var path = Path.Combine(folder, name + ".wav");
        using (var writer = new WaveFileWriter(path, new WaveFormat(48000, 16, 1)))
        {
            for (var i = 0; i < 3000; i++)
                writer.WriteSample(i % 100 / 200f);
        }
        return DrumSound.Load(path);
    }
}
