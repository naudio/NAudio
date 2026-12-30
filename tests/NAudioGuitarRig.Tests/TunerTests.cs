using System;
using NAudioGuitarRig.Engine;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class TunerTests
{
    [TestCase("B", 1)] // the low string of a seven-string
    [TestCase("D", 2)]
    [TestCase("E", 2)]
    [TestCase("A", 2)]
    [TestCase("D", 3)]
    [TestCase("G", 3)]
    [TestCase("B", 3)]
    [TestCase("E", 4)]
    [TestCase("E", 5)] // twelfth fret
    public void ReadsPluckedStringsToWithinACent(string note, int octave)
    {
        foreach (var sampleRate in new[] { 44100, 48000, 96000, 192000 })
        {
            foreach (var cents in new[] { -35.0, -4.0, 0.0, 12.0 })
            {
                var reading = Read(Pluck(Frequency(note, octave, cents), sampleRate), sampleRate);
                Assert.That(reading, Is.Not.Null, $"{sampleRate} Hz, {cents} cents: heard nothing");
                Assert.That((reading!.Value.Note, reading.Value.Octave), Is.EqualTo((note, octave)), $"{sampleRate} Hz, {cents} cents");
                Assert.That(reading.Value.Cents, Is.EqualTo(cents).Within(1), $"{sampleRate} Hz");
            }
        }
    }

    [Test]
    public void ShowsNothingForSilenceNoiseOrInvalidSamples()
    {
        var random = new Random(1);
        var noise = new float[24000];
        for (var i = 0; i < noise.Length; i++)
            noise[i] = (float)(random.NextDouble() - 0.5) * 0.2f;
        var quiet = Pluck(110, Signals.SampleRate);
        for (var i = 0; i < quiet.Length; i++)
            quiet[i] *= 0.001f;
        var invalid = Pluck(110, Signals.SampleRate);
        invalid[^100] = float.NaN;

        Assert.That(Read(new float[24000], Signals.SampleRate), Is.Null, "silence");
        Assert.That(Read(noise, Signals.SampleRate), Is.Null, "noise");
        Assert.That(Read(quiet, Signals.SampleRate), Is.Null, "very quiet");
        Assert.That(Read(invalid, Signals.SampleRate), Is.Null, "invalid");
        Assert.That(Read(Pluck(110, Signals.SampleRate), Signals.SampleRate), Is.Not.Null, "the check should hear a string");
    }

    [Test]
    public void WorksWhileMutedAndForgetsWhenStopped()
    {
        var chain = new RigChain([], []) { Muted = true };
        chain.Begin(Signals.SampleRate);
        chain.Process(Pluck(110, Signals.SampleRate), new float[Signals.SampleRate * 2]);
        Assert.That(chain.Tuner.Read()?.Note, Is.EqualTo("A"));
        chain.Tuner.IsOn = false;
        Assert.That(chain.Tuner.Read(), Is.Null, "turned off");
        chain.Tuner.IsOn = true;
        chain.End();
        Assert.That(chain.Tuner.Read(), Is.Null);
    }

    private static TunerReading? Read(float[] signal, int sampleRate)
    {
        var tuner = new Tuner();
        tuner.Begin(sampleRate);
        for (var i = 0; i + 64 <= signal.Length; i += 64)
        {
            tuner.Listen(signal.AsSpan(i, 64));
            if (i / 64 % 40 == 39)
                tuner.Read();
        }
        return tuner.Read();
    }

    private static double Frequency(string note, int octave, double cents)
    {
        var index = Array.IndexOf(["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"], note);
        return 440 * Math.Pow(2, (12 * (octave + 1) + index - 69 + cents / 100) / 12);
    }

    /// <summary>A second of a decaying string. Its overtones are slightly sharp, as a real string's are.</summary>
    private static float[] Pluck(double frequency, int sampleRate)
    {
        const double stiffness = 0.00005;
        var result = new float[sampleRate];
        for (var harmonic = 1; harmonic <= 12; harmonic++)
        {
            var overtone = frequency * harmonic * Math.Sqrt(1 + stiffness * harmonic * harmonic);
            if (overtone > sampleRate / 2.2)
                break;
            for (var i = 0; i < result.Length; i++)
            {
                var time = (double)i / sampleRate;
                result[i] += (float)(0.15 / harmonic * Math.Exp(-time * (1 + harmonic)) * Math.Sin(2 * Math.PI * overtone * time + harmonic));
            }
        }
        return result;
    }
}
