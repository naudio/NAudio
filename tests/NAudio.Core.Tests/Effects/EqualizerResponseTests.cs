using System;
using System.Linq;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Core.Tests.Effects;

[TestFixture]
[Category("UnitTest")]
public class EqualizerResponseTests
{
    private const int Size = 32768;
    private static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);

    private static EqualizerBand MakeBand(EqualizerBandType type) =>
        new() { Type = type, Frequency = 1000, Q = 0.9f, GainDb = 9, ShelfSlope = 0.8f };

    /// <summary>Measures what the equaliser really does, from the spectrum of a click that it processed.</summary>
    private static void AssertMatchesAudio(Equalizer equalizer)
    {
        equalizer.Configure(Format);
        var click = new float[Size];
        click[0] = 1;
        equalizer.Process(click);
        var spectrum = new Complex[Size / 2 + 1];
        new FftProcessor(Size).RealForward(click, spectrum);
        int[] bins = [.. Enumerable.Range(0, 60).Select(i => (int)(20 * Math.Pow(800, i / 59.0)))];
        float[] frequencies = [.. bins.Select(b => (float)b * Format.SampleRate / Size)];
        var response = new float[bins.Length];

        equalizer.GetResponse(frequencies, response);

        for (var i = 0; i < bins.Length; i++)
        {
            double x = spectrum[bins[i]].X, y = spectrum[bins[i]].Y;
            var measured = 10 * Math.Log10((x * x + y * y) * Size * Size);
            // rounding hides what is left in the deepest part of a notch
            if (measured > -60)
                Assert.That(response[i], Is.EqualTo(measured).Within(0.05), $"{frequencies[i]} Hz");
        }
    }

    [Test]
    public void ResponseOfEachTypeMatchesWhatItDoesToAudio([Values] EqualizerBandType type) =>
        AssertMatchesAudio(new Equalizer(MakeBand(type)));

    [Test]
    public void ResponseOfOverlappingBandsMatchesWhatTheyDoToAudio()
    {
        var equalizer = new GraphicEqualizer();
        for (var i = 0; i < equalizer.BandCount; i++)
            equalizer.SetBandGain(i, i % 3 * 6 - 4);
        AssertMatchesAudio(equalizer);
    }

    [Test]
    public void NeighbouringBandsAddUp()
    {
        var equalizer = new GraphicEqualizer();
        equalizer.Configure(Format);
        for (var i = 0; i < equalizer.BandCount; i++)
            equalizer.SetBandGain(i, 6);
        var gain = new float[1];
        // the settings count straight away, before any audio has been processed
        equalizer.GetResponse([1000], gain);
        Assert.That(gain[0], Is.GreaterThan(7));
    }

    [Test]
    public void NoBandsIsFlat()
    {
        var equalizer = new Equalizer();
        equalizer.Configure(Format);
        float[] gains = [1, 1, 1, 1];
        equalizer.GetResponse([0, 1000, 24000], gains);
        Assert.That(gains, Is.EqualTo(new float[] { 0, 0, 0, 1 }), "Only as many as there are frequencies");
    }

    [Test]
    public void GettingTheResponseLeavesTheAudioAlone()
    {
        var equalizer = new Equalizer(MakeBand(EqualizerBandType.Peaking));
        var untouched = new Equalizer(MakeBand(EqualizerBandType.Peaking));
        equalizer.Configure(Format);
        untouched.Configure(Format);
        float[] audio = [.. Enumerable.Range(0, 1000).Select(i => MathF.Sin(i * 0.1f))];
        float[] expected = [.. audio];
        equalizer.Process(audio.AsSpan(0, 500));
        equalizer.GetResponse([1000], new float[1]);
        equalizer.Process(audio.AsSpan(500));
        untouched.Process(expected);
        Assert.That(audio, Is.EqualTo(expected));
    }

    [Test]
    public void InvalidArgumentsThrow()
    {
        var equalizer = new Equalizer(MakeBand(EqualizerBandType.Peaking));
        Assert.Throws<InvalidOperationException>(() => equalizer.GetResponse([1000], new float[1]));
        equalizer.Configure(Format);
        Assert.Throws<ArgumentException>(() => equalizer.GetResponse([1000, 2000], new float[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => equalizer.GetResponse([-1], new float[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => equalizer.GetResponse([24001], new float[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => equalizer.GetResponse([float.NaN], new float[1]));
    }
}
