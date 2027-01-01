using System;
using System.Linq;
using NAudio.Wave;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
public class EqualizerTests
{
    private static readonly double[] Mixed = [6, -3, 4, 0, -8, 12, 5, -2, 0, 9];

    [TestCase(40)]
    [TestCase(125)]
    [TestCase(700)]
    [TestCase(1000)]
    [TestCase(9000)]
    public void TheCurveIsWhatIsHeard(double hz)
    {
        var equalizer = Make(new EqualizerSettings(true, -6, false, Mixed));
        var audio = Tone(hz, 0.1);
        equalizer.Process(audio);
        var heard = 20 * Math.Log10(audio.Skip(audio.Length / 2).Max() / 0.1);
        var curve = EqualizerCurve.Measure(Mixed, TestAudio.Rate);
        var point = Math.Log(hz / EqualizerCurve.LowestHz) / Math.Log(EqualizerCurve.HighestHz / EqualizerCurve.LowestHz) * (curve.Length - 1);
        var expected = curve[(int)point] + (curve[(int)point + 1] - curve[(int)point]) * (point - (int)point);
        Assert.That(heard, Is.EqualTo(expected - 6).Within(0.1));
    }

    [Test]
    public void ChangesNothingWhenItIsOffOrFlat()
    {
        var expected = Tone(1000, 0.5);
        var off = expected.ToArray();
        Make(new EqualizerSettings(false, 12, false, Mixed)).Process(off);
        Assert.That(off, Is.EqualTo(expected));
        var flat = expected.ToArray();
        Make(EqualizerSettings.Flat with { IsOn = true }).Process(flat);
        Assert.That(flat, Is.EqualTo(expected).Within(1e-5));
        Assert.That(EqualizerCurve.Measure(new double[10], TestAudio.Rate), Is.All.EqualTo(0).Within(1e-3));
    }

    [Test]
    public void TheCurveCanBeDrawnWhenTheRateIsLow() =>
        Assert.That(EqualizerCurve.Measure(Mixed, 33000), Has.All.InRange(-40, 40));

    [Test]
    public void TurningItOnAndOffDoesNotClick()
    {
        var equalizer = Make(new EqualizerSettings(false, 0, false, Mixed));
        var audio = Tone(100, 0.2);
        var third = audio.Length / 6 * 2;
        equalizer.Process(audio.AsSpan(0, third));
        equalizer.Apply(new EqualizerSettings(true, -3, false, Mixed));
        equalizer.Process(audio.AsSpan(third, third));
        equalizer.Apply(new EqualizerSettings(false, -3, false, new double[10]));
        equalizer.Process(audio.AsSpan(third * 2));
        var biggestStep = Enumerable.Range(1, audio.Length / 2 - 1).Max(i => Math.Abs(audio[i * 2] - audio[i * 2 - 2]));
        // The steepest part of the tone at its loudest is under 0.007.
        Assert.That(biggestStep, Is.LessThan(0.01));
    }

    [Test]
    public void ThePresetsAreUsable()
    {
        Assert.That(EqualizerPreset.All.Select(p => p.Name), Is.Unique);
        foreach (var preset in EqualizerPreset.All)
        {
            var settings = new EqualizerSettings(true, 0, true, preset.Gains);
            Assert.That(EqualizerSettings.Repair(settings).Gains, Is.EqualTo(preset.Gains), preset.Name);
        }
    }

    [Test]
    public void DamagedSettingsAreRepaired()
    {
        Assert.That(EqualizerSettings.Repair(null), Is.EqualTo(EqualizerSettings.Flat));
        Assert.That(EqualizerSettings.Repair(new(true, 0, true, [1, 2])), Is.EqualTo(EqualizerSettings.Flat));
        Assert.That(EqualizerSettings.Repair(new(true, double.NaN, true, Mixed)), Is.EqualTo(EqualizerSettings.Flat));
        var repaired = EqualizerSettings.Repair(new(true, -50, false, [99, .. Mixed.Skip(1)]));
        Assert.That((repaired.Preamp, repaired.Gains[0], repaired.Gains[1]), Is.EqualTo((-12.0, 12.0, -3.0)));
    }

    private static PlayerEqualizer Make(EqualizerSettings settings)
    {
        var equalizer = new PlayerEqualizer();
        equalizer.Apply(settings);
        equalizer.Configure(WaveFormat.CreateIeeeFloatWaveFormat(TestAudio.Rate, 2));
        return equalizer;
    }

    private static float[] Tone(double hz, double level) =>
        [.. Enumerable.Range(0, TestAudio.Rate * 2).Select(i => (float)(level * Math.Sin(2 * Math.PI * hz * (i / 2) / TestAudio.Rate)))];
}
