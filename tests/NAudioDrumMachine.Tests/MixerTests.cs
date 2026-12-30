using System;
using System.Diagnostics;
using System.Linq;
using NAudio.Dsp;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class MixerTests
{
    private const int SampleRate = 48000;

    [Test]
    public void MutedPadsAreSilentAndSoloOverridesMute()
    {
        var machine = Create(Constant(0.1f), Constant(0.2f), Constant(0.4f));
        for (var i = 0; i < 3; i++)
            machine.Hit(i, 127);
        Assert.That(Settle(machine), Is.EqualTo(0.7).Within(0.002));
        machine.Pads[1].IsMuted = true;
        Assert.That(Settle(machine), Is.EqualTo(0.5).Within(0.002));
        machine.Pads[1].IsSoloed = true;
        Assert.That(Settle(machine), Is.EqualTo(0.2).Within(0.002));
        machine.Pads[0].IsSoloed = true;
        Assert.That(Settle(machine), Is.EqualTo(0.3).Within(0.002));
        machine.Pads[0].IsSoloed = machine.Pads[1].IsSoloed = machine.Pads[1].IsMuted = false;
        Assert.That(Settle(machine), Is.EqualTo(0.7).Within(0.002));
    }

    [Test]
    public void MutingDoesNotClick()
    {
        var machine = Create(Constant(0.25f));
        machine.Hit(0, 127);
        Settle(machine);
        machine.Pads[0].IsMuted = true;
        var output = Left(Render(machine, 4800));
        Assert.That(output[^1], Is.Zero.Within(1e-6));
        Assert.That(LargestJump(output), Is.LessThan(0.01));
    }

    [Test]
    public void TheLowestLevelIsSilent()
    {
        var machine = Create(Constant(0.25f));
        machine.Pads[0].LevelDb = DrumPad.SilentDb;
        machine.Hit(0, 127);
        Assert.That(Settle(machine), Is.Zero.Within(1e-9));
    }

    [Test]
    public void PadPeaksFollowEachPad()
    {
        var machine = Create(Constant(0.1f), Constant(0.2f));
        machine.Pads[1].LevelDb = -6;
        machine.Hit(0, 127);
        machine.Hit(1, 127);
        Render(machine, 4800);
        Assert.That(machine.Pads[0].TakePeak(), Is.EqualTo(0.1).Within(0.001));
        Assert.That(machine.Pads[1].TakePeak(), Is.EqualTo(0.2 * Math.Pow(10, -0.3)).Within(0.001));
        Assert.That(machine.Pads[2].TakePeak(), Is.Zero);
    }

    [Test]
    public void ReverbKeepsRingingAfterTheSound()
    {
        Assert.That(TailRms(send: 0), Is.Zero.Within(1e-9));
        var tail = TailRms(send: 1);
        Assert.That(tail, Is.GreaterThan(0.001));
        Assert.That(TailRms(send: 0.5f), Is.EqualTo(tail / 2).Within(tail * 0.02));
        Assert.That(TailRms(send: 1, returnDb: -40), Is.Zero.Within(1e-6));

        static double TailRms(float send, float returnDb = 0)
        {
            var machine = Create(Noise(0.1));
            machine.Pads[0].ReverbSend = send;
            Set(machine.Effects.Reverb, "Return", returnDb);
            Render(machine, 4800);
            machine.Hit(0, 127);
            var tail = Render(machine, SampleRate / 2)[(12000 * 2)..];
            return Math.Sqrt(tail.Average(x => x * x));
        }
    }

    /// <summary>Otherwise turning up a send would mostly make the pad louder.</summary>
    [Test]
    public void SendsDoNotReturnTheDrySound()
    {
        var dry = Render(0, 0);
        Assert.That(Rms(dry), Is.GreaterThan(0.1));
        Assert.That(Render(1, 0), Is.EqualTo(dry).Within(1e-6f), "reverb");
        Assert.That(Render(0, 1), Is.EqualTo(dry).Within(1e-6f), "delay");

        // Stops before the reverb begins or the first echo arrives.
        static float[] Render(float reverb, float delay)
        {
            var machine = Create(Noise(0.1));
            (machine.Pads[0].ReverbSend, machine.Pads[0].DelaySend) = (reverb, delay);
            machine.Hit(0, 127);
            return MixerTests.Render(machine, machine.LatencyFrames + 480);
        }
    }

    [TestCase(-1, "Reverb")]
    [TestCase(1, "Reverb")]
    [TestCase(-1, "Delay")]
    [TestCase(1, "Delay")]
    public void BothSidesReachTheSends(float pan, string send)
    {
        var machine = Create(Noise(0.1));
        machine.Pads[0].Pan = pan;
        machine.Pads[0].ReverbSend = send == "Reverb" ? 1 : 0;
        machine.Pads[0].DelaySend = send == "Delay" ? 1 : 0;
        machine.Hit(0, 127);
        Assert.That(Rms(Render(machine, SampleRate / 2)[(12000 * 2)..]), Is.GreaterThan(0.001));
    }

    [TestCase(120, 4, 18000)] // a dotted eighth
    [TestCase(120, 0, 6000)]
    [TestCase(100, 5, 28800)]
    public void EchoesAreInTimeAndBounceFromSideToSide(double tempo, int time, int expected)
    {
        var machine = Create(Noise(0.005));
        machine.Pads[0].DelaySend = 1;
        Set(machine.Effects.Delay, "Time", time);
        machine.Tempo = tempo;
        Render(machine, SampleRate * 2); // for the delay to reach its new time
        machine.Hit(0, 127);
        var output = Render(machine, expected * 2 + 4800);
        var start = Onset(output, 0, 0);
        Assert.That(Onset(output, 0, start + 2400) - start, Is.EqualTo(expected).Within(3));
        Assert.That(Onset(output, 1, start + 2400) - start, Is.EqualTo(expected * 2).Within(6));
    }

    [Test]
    public void ChangingTheTempoDoesNotClickTheEchoes()
    {
        var machine = Create(Sine(200, 3));
        machine.Pads[0].DelaySend = 1;
        machine.Hit(0, 127);
        Render(machine, SampleRate);
        machine.Pads[0].LevelDb = -12;
        var steady = LargestJump(Left(Render(machine, 9600)));
        machine.Tempo = 90;
        // The pitch bends up as the time changes, so the slope can rise a little too.
        Assert.That(LargestJump(Left(Render(machine, SampleRate))), Is.LessThan(steady * 2));
    }

    [TestCase("Low", 40)]
    [TestCase("Mid", 900)]
    [TestCase("High", 16000)]
    public void EqBandsChangeTheirOwnPartOfTheSound(string band, double hz)
    {
        var change = Gain(hz, 12) / Gain(hz, 0);
        Assert.That(20 * Math.Log10(change), Is.EqualTo(12).Within(1.5));

        double Gain(double frequency, float db)
        {
            var machine = Create(Sine(frequency, 2, 0.05));
            var eq = machine.Effects.Master.Single(e => e.Name == "EQ");
            eq.IsOn = true;
            Set(eq, band, db);
            machine.Hit(0, 127);
            Render(machine, SampleRate);
            return Rms(Render(machine, SampleRate / 2));
        }
    }

    [Test]
    public void DriveAddsHarmonics()
    {
        Assert.That(ThirdHarmonic(on: false), Is.LessThan(1e-4));
        Assert.That(ThirdHarmonic(on: true), Is.GreaterThan(0.01));

        static double ThirdHarmonic(bool on)
        {
            var machine = Create(Sine(1000, 2));
            var drive = machine.Effects.Master.Single(e => e.Name == "Drive");
            drive.IsOn = on;
            Set(drive, "Drive", 12);
            machine.Hit(0, 127);
            Render(machine, SampleRate / 2);
            return Level(Left(Render(machine, 9600)), 3000);
        }
    }

    [Test]
    public void TheCompressorTurnsDownLoudSounds()
    {
        var machine = Create(Constant(0.5f));
        var compressor = machine.Effects.Master.Single(e => e.Name == "Compressor");
        Set(compressor, "Threshold", -18);
        Set(compressor, "Ratio", 3);
        Set(compressor, "Make-up", 0);
        machine.Hit(0, 127);
        Assert.That(Settle(machine), Is.EqualTo(0.5).Within(0.002));
        Assert.That(compressor.GainReductionDb, Is.Zero);
        compressor.IsOn = true;
        Render(machine, SampleRate / 2);
        // 12 dB over the threshold at 3:1 is turned down by 8 dB.
        Assert.That(compressor.GainReductionDb, Is.EqualTo(8).Within(0.1));
        Assert.That(Settle(machine), Is.EqualTo(0.5 * Math.Pow(10, -8 / 20.0)).Within(0.005));
    }

    [Test]
    public void TurningKnobsNeverClicks() => Assert.Multiple(() =>
    {
        foreach (var name in new Func<DrumMachine, EffectUnit>[] { m => m.Effects.Reverb, m => m.Effects.Delay, m => m.Effects.Master[0], m => m.Effects.Master[1], m => m.Effects.Master[2] })
        {
            foreach (var index in Enumerable.Range(0, name(Create()).Parameters.Count))
            {
                var steady = Roughness(false);
                // The delay bends the pitch of its echoes while its time changes.
                var allowance = name(Create()).Parameters[index].Name == "Time" ? 2e-4 : 1e-4;
                Assert.That(Roughness(true), Is.LessThan(steady * 1.5 + allowance), $"{name(Create()).Name} {name(Create()).Parameters[index].Name}");

                // Plays a low note and keeps what is above 8 kHz, which a click would fill.
                double Roughness(bool turn)
                {
                    var machine = Create(Sine(110, 3, 0.2));
                    machine.Pads[0].ReverbSend = machine.Pads[0].DelaySend = 0.5f;
                    var unit = name(machine);
                    unit.IsOn = true;
                    var knob = unit.Parameters[index];
                    machine.Hit(0, 127);
                    Render(machine, SampleRate);
                    var span = knob.Maximum - knob.Minimum;
                    var original = knob.Value;
                    var (first, second) = (BiQuadFilter.HighPassFilter(SampleRate, 8000, 0.7f), BiQuadFilter.HighPassFilter(SampleRate, 8000, 0.7f));
                    var worst = 0f;
                    for (var i = 0; i < 100; i++)
                    {
                        if (turn && i >= 20 && i % 5 == 0)
                            knob.Value = Math.Clamp(original + (i % 2 == 0 ? 0.1f : -0.1f) * span, knob.Minimum, knob.Maximum);
                        foreach (var x in Left(Render(machine, 480)))
                        {
                            var y = second.Transform(first.Transform(x));
                            if (i >= 10)
                                worst = MathF.Max(worst, MathF.Abs(y));
                        }
                    }
                    return worst;
                }
            }
        }
    });

    [Test]
    public void LongSilenceDoesNotSlowTheEffectsDown()
    {
        var machine = Create(Noise(0.1));
        machine.Pads[0].ReverbSend = machine.Pads[0].DelaySend = 1;
        foreach (var unit in machine.Effects.All)
            unit.IsOn = true;
        var buffer = new float[SampleRate * 2];
        machine.Hit(0, 127);
        machine.Read(buffer);
        var early = Time();
        // Long enough for the tails to fall to numbers too small for a float to hold normally.
        for (var i = 0; i < 90; i++)
            machine.Read(buffer);
        Assert.That(Time(), Is.LessThan(early * 2));

        double Time() => Enumerable.Range(0, 5).Min(_ =>
        {
            var clock = Stopwatch.StartNew();
            machine.Read(buffer);
            return clock.Elapsed.TotalMilliseconds;
        });
    }

    private static void Set(EffectUnit unit, string name, float value) => unit.Parameters.Single(p => p.Name == name).Value = value;

    private static DrumMachine Create(params DrumSound[] sounds) => new(
        [.. Enumerable.Range(0, 16).Select(i => new DrumPad(i + 1, 36 + i, i < sounds.Length ? sounds[i] : Constant(0)))], SampleRate);

    private static DrumSound Constant(float value) => Sound(SampleRate * 5, _ => value);

    private static DrumSound Sine(double hz, double seconds, double level = 0.5) =>
        Sound((int)(seconds * SampleRate), i => level * Math.Sin(2 * Math.PI * hz * i / SampleRate));

    private static DrumSound Noise(double seconds)
    {
        var random = new Random(1);
        return Sound((int)(seconds * SampleRate), _ => random.NextDouble() - 0.5);
    }

    private static DrumSound Sound(int frames, Func<int, double> value) =>
        DrumSound.FromSamples("Test", SampleRate, [.. Enumerable.Range(0, frames).Select(i => (float)value(i))]);

    private static float Settle(DrumMachine machine) => Render(machine, 4800)[^1];

    private static float[] Render(DrumMachine machine, int frames)
    {
        var output = new float[frames * 2];
        machine.Read(output);
        return output;
    }

    private static float[] Left(float[] stereo) => [.. stereo.Where((_, i) => i % 2 == 0)];

    private static double LargestJump(float[] x) => Enumerable.Range(1, x.Length - 1).Max(i => Math.Abs(x[i] - x[i - 1]));

    private static double Rms(float[] x) => Math.Sqrt(x.Average(v => (double)v * v));

    private static int Onset(float[] stereo, int side, int from)
    {
        for (var i = from; i < stereo.Length / 2; i++)
        {
            if (Math.Abs(stereo[i * 2 + side]) > 0.01)
                return i;
        }
        return -1;
    }

    private static double Level(float[] x, double hz)
    {
        double re = 0, im = 0;
        for (var i = 0; i < x.Length; i++)
        {
            re += x[i] * Math.Cos(2 * Math.PI * hz * i / SampleRate);
            im += x[i] * Math.Sin(2 * Math.PI * hz * i / SampleRate);
        }
        return 2 * Math.Sqrt(re * re + im * im) / x.Length;
    }
}
