using System;
using System.Linq;
using NAudio.Effects;
using NAudio.Wave;
using NAudioGuitarRig.Engine;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class DelayReverbEqTests
{
    [Test]
    public void EqualizerBandsReachTheirGain()
    {
        for (var band = 0; band < GraphicEqEffect.Frequencies.Count; band++)
        {
            foreach (var gain in new[] { -15f, 15f })
            {
                var eq = new GraphicEqEffect();
                eq.SetGain(band, gain);
                var frequency = GraphicEqEffect.Frequencies[band];
                Assert.That(Gain(eq, frequency), Is.EqualTo(gain).Within(0.1), $"{frequency} Hz");
                Assert.That(Math.Abs(Gain(eq, band < 4 ? frequency * 16 : frequency / 16)), Is.LessThan(1), "far away");
            }
        }
        var level = new GraphicEqEffect();
        level.LevelDb = -6;
        Assert.That(Gain(level, 500), Is.EqualTo(-6).Within(0.01));

        static double Gain(GraphicEqEffect eq, double frequency) =>
            Signals.Decibels(Signals.Amplitude(Run(eq, Signals.Sine(frequency, 0.1, 96000)), frequency) / 0.1);
    }

    [Test]
    public void FlatEqualizerChangesNothing()
    {
        var input = Signals.Sine(440, 0.5, 4800);
        Assert.That(Run(new GraphicEqEffect(), (float[])input.Clone()), Is.EqualTo(input).Within(1e-6));
    }

    [Test]
    public void EqualizerRunsOutOfHeadroomGently()
    {
        var eq = new GraphicEqEffect();
        eq.LevelDb = 15;
        var output = Run(eq, Signals.Sine(440, 0.9, 4800));
        Assert.That(output.Max(Math.Abs), Is.InRange(1.5, 2.0));
    }

    [TestCase("Bass", 50, 5000)]
    [TestCase("Middle", 550, 12000)]
    [TestCase("Treble", 12000, 80)]
    public void AmpToneKnobsShapeTheirOwnArea(string name, double inside, double outside)
    {
        foreach (var (position, decibels) in new[] { (0f, -12), (5f, 0), (10f, 12) })
        {
            Assert.That(Gain(inside, position), Is.EqualTo(decibels).Within(1), $"{name} at {position}");
            Assert.That(Gain(outside, position), Is.EqualTo(0).Within(1), $"{name} at {position}, far away");
        }

        double Gain(double frequency, float position)
        {
            var tone = PedalCatalog.CreateAmpTone();
            tone.Parameters.First(p => p.Name == name).Value = position;
            return Signals.Decibels(Signals.Amplitude(Run(tone, Signals.Sine(frequency, 0.1, 96000)), frequency) / 0.1);
        }
    }

    [Test]
    public void AmpToneChangesNothingAtFiveAndDoesNotClick()
    {
        var input = Signals.Sine(110, 0.5, 48000);
        var tone = PedalCatalog.CreateAmpTone();
        Assert.That(Run(tone, (float[])input.Clone()), Is.EqualTo(input).Within(1e-6));

        var output = (float[])input.Clone();
        for (var i = 0; i < output.Length; i += 64)
        {
            if (i == 24000) // near a peak of the note
                tone.SetState(new PedalState(tone.Name, true, new System.Collections.Generic.Dictionary<string, float> { ["Bass"] = 10f, ["Middle"] = 0f, ["Treble"] = 10f }));
            tone.Process(output.AsSpan(i, 64));
        }
        var bend = Enumerable.Range(2, output.Length - 2).Max(i => Math.Abs(output[i] - 2 * output[i - 1] + output[i - 2]));
        Assert.That(output.AsSpan(36000).ToArray().Max(), Is.GreaterThan(0.6), "the knobs did nothing");
        Assert.That(bend, Is.LessThan(0.002));
        tone.SetState(new PedalState(tone.Name, true));
        Assert.That(tone.Parameters.Select(p => p.Value), Is.All.EqualTo(5f), "knobs that weren't saved should be reset");
    }

    [Test]
    public void DwellKeepsASimilarLevel()
    {
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        var levels = new[] { 0f, 0.3f, 0.6f, 1f }.Select(dwell =>
        {
            var effect = new RecordedReverbEffect(AmpCatalog.SpringReverb) { Dwell = dwell, Mix = 1f };
            effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
            var signal = recording[..(sampleRate * 5)];
            effect.Process(signal);
            return Signals.Decibels(Signals.Rms(signal));
        }).ToArray();
        TestContext.Out.WriteLine("Dwell levels: " + string.Join(", ", levels.Select(l => $"{l:F1}")));
        Assert.That(levels.Max() - levels.Min(), Is.LessThan(6));
    }

    [Test]
    public void EachVintageRepeatIsQuieterAndDuller()
    {
        var output = Run(new VintageDelayEffect { DelayMs = 200f, Feedback = 0.6f, Mix = 1f }, Burst());
        var echoes = Enumerable.Range(1, 3).Select(n => output.AsSpan(9600 * n, 4800).ToArray()).ToArray();
        Assert.That(Signals.Rms(output.AsSpan(4800, 4000)), Is.LessThan(1e-4), "sound between the echoes");
        for (var i = 1; i < 3; i++)
        {
            Assert.That(Signals.Rms(echoes[i]), Is.InRange(0.1 * Signals.Rms(echoes[i - 1]), 0.7 * Signals.Rms(echoes[i - 1])));
            Assert.That(Brightness(echoes[i]), Is.LessThan(0.95 * Brightness(echoes[i - 1])));
        }
    }

    [Test]
    public void BucketBrigadeIsDullerAtLongTimes()
    {
        var quick = Run(new VintageDelayEffect { DelayMs = 100f, Feedback = 0f, DullsBeyondMs = 180f, Mix = 1f }, Burst());
        var slow = Run(new VintageDelayEffect { DelayMs = 600f, Feedback = 0f, DullsBeyondMs = 180f, Mix = 1f }, Burst());
        Assert.That(Brightness(slow.AsSpan(28800, 4800).ToArray()), Is.LessThan(0.7 * Brightness(quick.AsSpan(4800, 4800).ToArray())));
    }

    [Test]
    public void VintageRepeatsBounceFromSideToSide([Values] bool pingPong)
    {
        var effect = new VintageDelayEffect { DelayMs = 200f, Feedback = 0.6f, Mix = 1f, PingPong = pingPong ? 1f : 0f };
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 2));
        var mono = Run(new VintageDelayEffect { DelayMs = 200f, Feedback = 0.6f, Mix = 1f }, Burst());
        var signal = Burst().SelectMany(x => new[] { x, x }).ToArray();
        effect.Process(signal);
        for (var echo = 1; echo <= 4; echo++)
        {
            var side = echo % 2 == 1 ? 0 : 1;
            for (var i = 9600 * echo; i < 9600 * echo + 4800; i++)
            {
                // Each repeat should sound as it does in mono, but on one side only.
                Assert.That(signal[i * 2 + side], Is.EqualTo(mono[i]).Within(1e-4), $"echo {echo}");
                Assert.That(signal[i * 2 + 1 - side], Is.EqualTo(pingPong ? 0f : mono[i]).Within(1e-3), $"echo {echo}, other side");
            }
        }
    }

    [Test]
    public void EndlessRepeatsStayUnderControl([Values("Rust Tape", "Cocoa Bucket")] string name, [Values(1, 2)] int channels)
    {
        var pedal = PedalCatalog.Create(name);
        pedal.Parameters.First(p => p.Name == "Repeats").Value = 10f;
        pedal.Parameters.First(p => p.Name == "Mix").Value = 10f;
        pedal.Parameters.First(p => p.Name == PedalCatalog.StereoName).Value = 1f;
        pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, channels));
        var signal = Signals.Sine(440, 0.5, Signals.SampleRate * 30).SelectMany(x => Enumerable.Repeat(x, channels)).ToArray();
        Array.Clear(signal, Signals.SampleRate * channels, signal.Length - Signals.SampleRate * channels);
        pedal.Process(signal);
        TestContext.Out.WriteLine($"{name}: peak {signal.Max(Math.Abs):F2}, after 30 s {signal[^Signals.SampleRate..].Max(Math.Abs):F3}");
        Assert.That(signal.Max(Math.Abs), Is.LessThan(0.6));
    }

    [Test]
    public void RecordedReverbsRingOnWithoutTheWhine([Values(44100, 48000, 96000)] int sampleRate, [Values] bool plate)
    {
        var effect = new RecordedReverbEffect(plate ? AmpCatalog.PlateReverb : AmpCatalog.SpringReverb) { Mix = 1f, Tone = 1f };
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2));
        var signal = new float[sampleRate * 2 * 5];
        signal[0] = signal[1] = 1f;
        effect.Process(signal);
        var early = Decibels(0, 0.3);
        var middle = Decibels(0.8, 1.1);
        Assert.That(early - middle, Is.InRange(15, 40), "decay over 0.8 s");
        Assert.That(early - Decibels(1.6, 1.9), Is.InRange(25, 90), "the whine is still there");
        Assert.That(early - Decibels(4, 4.9), Is.GreaterThan(90));
        if (plate)
            Assert.That(Enumerable.Range(0, sampleRate).Any(i => Math.Abs(signal[i * 2] - signal[i * 2 + 1]) > 1e-3), "it should be in stereo");

        double Decibels(double from, double to) =>
            Signals.Decibels(Signals.Rms(signal.AsSpan((int)(from * sampleRate) * 2, (int)((to - from) * sampleRate) * 2)));
    }

    private static float[] Run(IAudioEffect effect, float[] signal)
    {
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
        effect.Process(signal);
        return signal;
    }

    /// <summary>50 ms of noise, then silence.</summary>
    private static float[] Burst()
    {
        var random = new Random(1);
        var signal = new float[Signals.SampleRate];
        for (var i = 0; i < 2400; i++)
            signal[i] = (float)(random.NextDouble() - 0.5) * 0.4f;
        return signal;
    }

    /// <summary>The size of the steps between samples compared with the samples: higher means more treble.</summary>
    private static double Brightness(float[] signal)
    {
        var steps = new float[signal.Length - 1];
        for (var i = 0; i < steps.Length; i++)
            steps[i] = signal[i + 1] - signal[i];
        return Signals.Rms(steps) / Signals.Rms(signal);
    }
}
