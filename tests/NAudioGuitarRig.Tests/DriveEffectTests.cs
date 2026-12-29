using System;
using System.Collections.Generic;
using NAudio.Wave;
using NAudioGuitarRig.Engine;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class DriveEffectTests
{
    private static readonly Dictionary<string, Func<DriveEffect>> Drives = new()
    {
        ["Screamer"] = () => new ScreamerEffect(),
        ["Steed"] = () => new SteedEffect(),
        ["Blues"] = () => new BluesEffect(),
        ["Rodent"] = () => new RodentEffect(),
    };

    private static IEnumerable<string> Names => Drives.Keys;

    [Test]
    public void DriveAddsDistortion([ValueSource(nameof(Names))] string name)
    {
        var low = Distortion(Run(name, Signals.Sine(400, 0.01, 96000), drive: 0f));
        var middle = Distortion(Run(name, Signals.Sine(400, 0.01, 96000), drive: 0.5f));
        var high = Distortion(Run(name, Signals.Sine(400, 0.01, 96000), drive: 1f));
        TestContext.Out.WriteLine($"{name}: distortion {low:P1}, {middle:P1}, {high:P1} with the drive at 0, 5 and 10");
        Assert.That(low, Is.LessThan(0.12));
        Assert.That(middle, Is.GreaterThan(low));
        Assert.That(high, Is.GreaterThan(0.15));
    }

    [Test]
    public void DriveDoesNotChangeTheVolumeWildly([ValueSource(nameof(Names))] string name)
    {
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        var guitar = recording[..(sampleRate * 3)];
        var levels = new double[3];
        for (var i = 0; i < 3; i++)
            levels[i] = Signals.Decibels(Signals.Rms(Run(name, guitar, drive: 0.1f + 0.4f * i)) / Signals.Rms(guitar));
        TestContext.Out.WriteLine($"{name}: {levels[0]:+0.0;-0.0}, {levels[1]:+0.0;-0.0}, {levels[2]:+0.0;-0.0} dB with the drive at 1, 5 and 9");
        Assert.That(levels, Is.All.InRange(-8, 12));
    }

    [Test]
    public void ToneChangesTheTreble([ValueSource(nameof(Names))] string name)
    {
        var down = Signals.Amplitude(Run(name, Signals.Sine(4000, 0.001, 96000), drive: 0.2f, tone: 0f), 4000);
        var up = Signals.Amplitude(Run(name, Signals.Sine(4000, 0.001, 96000), drive: 0.2f, tone: 1f), 4000);
        if (name == "Rodent")
            (down, up) = (up, down); // its filter knob works the other way round
        Assert.That(up, Is.GreaterThan(1.8 * down));
    }

    [Test]
    public void AliasingIsLowAtFullDrive([ValueSource(nameof(Names))] string name)
    {
        const double Tone = 1319; // close to the highest note on a guitar
        var output = Run(name, Signals.Sine(Tone, 0.2, 96000), drive: 1f, tone: name == "Rodent" ? 0f : 1f);
        var worst = 0.0;
        for (var n = (int)(24000 / Tone) + 1; n < 300; n++)
        {
            var folded = n * Tone % 48000;
            folded = Math.Min(folded, 48000 - folded);
            if (Math.Abs(folded / Tone - Math.Round(folded / Tone)) > 0.001 && folded > 20)
                worst = Math.Max(worst, Signals.Amplitude(output, folded));
        }
        var decibels = Signals.Decibels(worst / Signals.Amplitude(output, Tone));
        TestContext.Out.WriteLine($"{name}: worst alias {decibels:F0} dB relative to the note");
        Assert.That(decibels, Is.LessThan(-55));
    }

    [Test]
    public void ExtremeInputStaysFinite([ValueSource(nameof(Names))] string name)
    {
        foreach (var sample in Run(name, Signals.Sine(100, 100, 48000), drive: 1f))
            Assert.That(float.IsFinite(sample));
    }

    private static DriveEffect Create(string name, float drive, float tone)
    {
        var effect = Drives[name]();
        effect.Drive = drive;
        effect.Tone = tone;
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
        return effect;
    }

    private static float[] Run(string name, float[] input, float drive, float tone = 0.5f)
    {
        var output = (float[])input.Clone();
        Create(name, drive, tone).Process(output);
        return output;
    }

    private static double Distortion(float[] signal)
    {
        double harmonics = 0;
        for (var n = 2; n <= 10; n++)
            harmonics += Math.Pow(Signals.Amplitude(signal, n * 400), 2);
        return Math.Sqrt(harmonics) / Signals.Amplitude(signal, 400);
    }
}
