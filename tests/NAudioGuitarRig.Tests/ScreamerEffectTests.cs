using System;
using NAudio.Wave;
using NAudioGuitarRig.Engine;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class ScreamerEffectTests
{
    [Test]
    public void ClipperSolutionSatisfiesTheCircuitEquation()
    {
        foreach (var resistance in new[] { 51e3, 200e3, 551e3 })
        {
            for (var exponent = -9.0; exponent <= -2.0; exponent += 0.25)
            {
                var current = Math.Pow(10, exponent);
                var v = (double)ScreamerEffect.SolveClipper((float)current, (float)(1 / resistance));
                var result = v / resistance + 2 * 2.52e-9 * Math.Sinh(v / 0.0453);
                Assert.That(result, Is.EqualTo(current).Within(1).Percent, $"R = {resistance}, I = {current}");
                Assert.That(ScreamerEffect.SolveClipper((float)-current, (float)(1 / resistance)), Is.EqualTo((float)-v));
            }
        }
    }

    [Test]
    public void DriveAddsDistortion()
    {
        // A soft 13 mV note: anything louder clips at every setting, as it does on the real pedal.
        var low = Distortion(Run(Signals.Sine(400, 0.003, 96000), drive: 0f), 400);
        var high = Distortion(Run(Signals.Sine(400, 0.003, 96000), drive: 1f), 400);
        TestContext.Out.WriteLine($"Distortion at 400 Hz: {low:P1} to {high:P1}");
        Assert.That(high, Is.GreaterThan(5 * low));
        Assert.That(high, Is.GreaterThan(0.1));
    }

    [Test]
    public void QuietNotesStayCleanerThanLoudOnes()
    {
        var quiet = Distortion(Run(Signals.Sine(400, 0.001, 96000), drive: 0.3f), 400);
        var loud = Distortion(Run(Signals.Sine(400, 0.2, 96000), drive: 0.3f), 400);
        Assert.That(quiet, Is.LessThan(loud / 2));
    }

    [Test]
    public void BassIsAmplifiedLessThanMids()
    {
        // Too quiet to clip, so this measures the gain in front of the diodes.
        var bass = Signals.Amplitude(Run(Signals.Sine(80, 0.0001, 96000), drive: 0.5f, tone: 1f), 80);
        var mids = Signals.Amplitude(Run(Signals.Sine(1000, 0.0001, 96000), drive: 0.5f, tone: 1f), 1000);
        TestContext.Out.WriteLine($"1 kHz is {Signals.Decibels(mids / bass):F1} dB louder than 80 Hz");
        Assert.That(mids, Is.GreaterThan(3 * bass));
    }

    [Test]
    public void ToneBrightensTheSound()
    {
        var dark = Run(Signals.Sine(3000, 0.01, 96000), drive: 0.2f, tone: 0f);
        var bright = Run(Signals.Sine(3000, 0.01, 96000), drive: 0.2f, tone: 1f);
        Assert.That(Signals.Amplitude(bright, 3000), Is.GreaterThan(2 * Signals.Amplitude(dark, 3000)));
    }

    [Test]
    public void AliasingIsLowAtFullDrive()
    {
        // Close to the highest note on a guitar. Harmonics above 24 kHz fold back
        // to frequencies that aren't harmonics of the note.
        const double Tone = 1319;
        var input = Signals.Sine(Tone, 0.2, 96000);
        var naive = new float[input.Length];
        for (var i = 0; i < input.Length; i++)
            naive[i] = Math.Clamp(input[i] * 100f, -1f, 1f);

        var naiveDb = WorstAlias(naive);
        var pedalDb = WorstAlias(Run(input, drive: 1f, tone: 1f));
        TestContext.Out.WriteLine($"Worst alias relative to the note: naive clipper {naiveDb:F0} dB, pedal {pedalDb:F0} dB");
        Assert.That(naiveDb, Is.GreaterThan(-35), "the check should see aliasing in a clipper without oversampling");
        Assert.That(pedalDb, Is.LessThan(-50));

        static double WorstAlias(float[] signal)
        {
            var worst = 0.0;
            for (var n = (int)(24000 / Tone) + 1; n < 100; n++)
            {
                var folded = n * Tone % 48000;
                folded = Math.Min(folded, 48000 - folded);
                var isHarmonic = Math.Abs(folded / Tone - Math.Round(folded / Tone)) < 0.001;
                if (!isHarmonic && folded > 20)
                    worst = Math.Max(worst, Signals.Amplitude(signal, folded));
            }
            return Signals.Decibels(worst / Signals.Amplitude(signal, Tone));
        }
    }

    [Test]
    public void ExtremeInputStaysFinite()
    {
        foreach (var sample in Run(Signals.Sine(100, 100, 96000), drive: 1f))
            Assert.That(float.IsFinite(sample));
    }

    private static float[] Run(float[] input, float drive, float tone = 0.5f)
    {
        var effect = new ScreamerEffect { Drive = drive, Tone = tone };
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
        var output = (float[])input.Clone();
        effect.Process(output);
        return output;
    }

    private static double Distortion(float[] signal, double fundamental)
    {
        double harmonics = 0;
        for (var n = 2; n <= 10; n++)
            harmonics += Math.Pow(Signals.Amplitude(signal, n * fundamental), 2);
        return Math.Sqrt(harmonics) / Signals.Amplitude(signal, fundamental);
    }
}
