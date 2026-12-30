using System;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudioTests.Effects;

[TestFixture]
[Category("UnitTest")]
public class TempoTimeTests
{
    [Test]
    public void QuarterNoteAt120TempoIsHalfASecond()
    {
        Assert.That(TempoTime.Seconds(120.0, NoteDivision.Quarter), Is.EqualTo(0.5).Within(1e-12));
        Assert.That(TempoTime.Hertz(120.0, NoteDivision.Quarter), Is.EqualTo(2.0).Within(1e-12));
    }

    [Test]
    public void DottedAndTripletScale()
    {
        Assert.That(TempoTime.Seconds(120.0, NoteDivision.DottedQuarter), Is.EqualTo(0.75).Within(1e-12));
        Assert.That(TempoTime.Seconds(120.0, NoteDivision.TripletEighth), Is.EqualTo(0.5 / 3.0).Within(1e-12));
    }

    [Test]
    public void RejectsNonPositiveTempo()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TempoTime.Seconds(0.0, NoteDivision.Quarter));
    }
}

[TestFixture]
[Category("UnitTest")]
public class LfoTests
{
    [Test]
    public void SineStaysInRange()
    {
        var lfo = new Lfo(48000) { FrequencyHz = 100f };
        for (var i = 0; i < 5000; i++)
        {
            var v = lfo.Process();
            Assert.That(v, Is.InRange(-1.0001f, 1.0001f));
        }
    }

    [Test]
    public void SquareIsBipolarBinary()
    {
        var lfo = new Lfo(48000) { Waveform = LfoWaveform.Square, FrequencyHz = 50f };
        for (var i = 0; i < 2000; i++)
        {
            var v = lfo.Process();
            Assert.That(v == 1f || v == -1f, Is.True);
        }
    }

    [Test]
    public void SampleAndHoldIsDeterministic()
    {
        var a = new Lfo(48000) { Waveform = LfoWaveform.SampleAndHold, FrequencyHz = 200f };
        var b = new Lfo(48000) { Waveform = LfoWaveform.SampleAndHold, FrequencyHz = 200f };
        for (var i = 0; i < 1000; i++)
            Assert.That(a.Process(), Is.EqualTo(b.Process()));
    }

    [Test]
    public void SyncToTempoSetsFrequency()
    {
        var lfo = new Lfo(48000);
        lfo.SyncToTempo(120.0, NoteDivision.Quarter);
        Assert.That(lfo.FrequencyHz, Is.EqualTo(2f).Within(1e-4f));
    }

    [Test]
    public void RejectsNonPositiveFrequency()
    {
        var lfo = new Lfo(48000);
        Assert.Throws<ArgumentOutOfRangeException>(() => lfo.FrequencyHz = 0f);
    }
}

[TestFixture]
[Category("UnitTest")]
public class DelayEffectTests
{
    private static WaveFormat Mono => WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);

    [Test]
    public void ProducesADelayedEcho()
    {
        var delay = new DelayEffect { DelayMs = 10f, Feedback = 0f, Mix = 0.5f };
        delay.Configure(Mono);

        var buffer = new float[2048];
        buffer[0] = 1f;
        delay.Process(buffer);

        // 10 ms @ 48 kHz ≈ 480 samples.
        float echo = 0f;
        for (var i = 470; i <= 490; i++)
            echo = MathF.Max(echo, MathF.Abs(buffer[i]));

        Assert.That(echo, Is.GreaterThan(0.2f));
        Assert.That(MathF.Abs(buffer[5]), Is.LessThan(0.05f));
    }

    [Test]
    public void TempoSyncRunsCleanly()
    {
        var delay = new DelayEffect { TempoSync = true, Tempo = 120, Division = NoteDivision.Sixteenth };
        delay.Configure(Mono);

        var buffer = new float[4096];
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = MathF.Sin(i * 0.05f);
        delay.Process(buffer);

        foreach (var s in buffer)
            Assert.That(float.IsFinite(s), Is.True);
    }

    [Test]
    public void EffectiveDelayReportsTheTempoSyncedTime()
    {
        // 1/4 note at 120 BPM = 0.5 s = 500 ms.
        var delay = new DelayEffect { TempoSync = true, Tempo = 120, Division = NoteDivision.Quarter };
        Assert.That(delay.EffectiveDelayMs, Is.EqualTo(500f).Within(0.5f));

        delay.TempoSync = false;
        delay.DelayMs = 250f;
        Assert.That(delay.EffectiveDelayMs, Is.EqualTo(250f).Within(0.5f));
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(2, true)]
    public void ChangingTheDelayTimeWhilePlayingDoesNotClick(int channels, bool pingPong)
    {
        var delay = new DelayEffect { DelayMs = 100f, Feedback = 0.4f, PingPong = pingPong, Mix = 1f };
        delay.Configure(WaveFormat.CreateIeeeFloatWaveFormat(48000, channels));
        var frame = 0;
        var last = new float[channels];
        var steady = LargestStep(48000);
        delay.DelayMs = 152f;
        Assert.That(LargestStep(48000), Is.LessThan(steady * 1.5f));
        delay.DelayMs = 100f;
        Assert.That(LargestStep(48000), Is.LessThan(steady * 1.5f));

        // How far a tone moves between one sample and the next, once the echoes have built up.
        float LargestStep(int frames)
        {
            var buffer = new float[480 * channels];
            var largest = 0f;
            for (var done = 0; done < frames; done += 480)
            {
                for (var i = 0; i < buffer.Length; i++)
                    buffer[i] = MathF.Sin((frame + i / channels) * 0.03f);
                frame += 480;
                delay.Process(buffer);
                for (var i = 0; i < buffer.Length; i++)
                {
                    if (frame > 24000)
                        largest = MathF.Max(largest, MathF.Abs(buffer[i] - last[i % channels]));
                    last[i % channels] = buffer[i];
                }
            }
            return largest;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TheDelayTimeReachesItsNewValueExactly(bool tempoSync)
    {
        var delay = new DelayEffect { DelayMs = 500f, TempoSync = tempoSync, Tempo = 120, Feedback = 0f, Mix = 1f };
        delay.Configure(Mono);
        delay.Process(new float[4800]);
        delay.DelayMs = 250f;
        delay.Tempo = 240;
        delay.Process(new float[48000 * 3]);

        var buffer = new float[24000];
        buffer[0] = 1f;
        delay.Process(buffer);
        Assert.That(buffer[12000], Is.EqualTo(1f));
    }

    [Test]
    public void ResetGoesStraightToANewDelayTime()
    {
        var delay = new DelayEffect { DelayMs = 500f, Feedback = 0f, Mix = 1f };
        delay.Configure(Mono);
        delay.Process(new float[4800]);
        delay.DelayMs = 250f;
        delay.Reset();

        var buffer = new float[24000];
        buffer[0] = 1f;
        delay.Process(buffer);
        Assert.That(buffer[12000], Is.EqualTo(1f));
    }

    [Test]
    public void PingPongBouncesAMonoSourceBetweenChannels()
    {
        var stereo = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var delay = new DelayEffect
        {
            PingPong = true,
            DelayMs = 5f, // 240 samples @ 48 kHz
            Feedback = 0.6f,
            Mix = 1f
        };
        delay.Configure(stereo);

        var buffer = new float[2048 * 2];
        buffer[0] = 1f; // a centred (mono) impulse
        buffer[1] = 1f;
        delay.Process(buffer);

        static (float l, float r) Energy(float[] b, int from, int to)
        {
            float l = 0f, r = 0f;
            for (var f = from; f < to; f++)
            {
                l += MathF.Abs(b[f * 2]);
                r += MathF.Abs(b[f * 2 + 1]);
            }
            return (l, r);
        }

        var first = Energy(buffer, 220, 280);   // ~1st echo
        var second = Energy(buffer, 460, 520);   // ~2nd echo

        // First echo predominantly on the left, second predominantly on the
        // right — i.e. it actually ping-pongs from a mono source.
        Assert.That(first.l, Is.GreaterThan(first.r * 5f));
        Assert.That(second.r, Is.GreaterThan(second.l * 5f));
    }
}

[TestFixture]
[Category("UnitTest")]
public class StereoModulationTests
{
    private const int Rate = 48000;

    private static AudioEffect Create(string name, float stereoPhase) => name switch
    {
        "Chorus" => new ChorusEffect { StereoPhase = stereoPhase, RateHz = 2f, Mix = 1f },
        "Phaser" => new PhaserEffect { StereoPhase = stereoPhase, RateHz = 2f, Mix = 1f },
        _ => new TremoloEffect { StereoPhase = stereoPhase, RateHz = 2f },
    };

    private static float[] Play(AudioEffect effect, int channels, int frames)
    {
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Rate, channels));
        var buffer = new float[frames * channels];
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = MathF.Sin(i / channels * 0.05f);
        effect.Process(buffer);
        return buffer;
    }

    [Test]
    public void StereoPhaseMovesOnlyTheRightChannel([Values("Chorus", "Phaser", "Tremolo")] string name)
    {
        var together = Play(Create(name, 0f), 2, Rate);
        var apart = Play(Create(name, 180f), 2, Rate);
        var mono = Play(Create(name, 180f), 1, Rate);
        var largest = 0f;
        for (var i = 0; i < Rate; i++)
        {
            Assert.That(together[i * 2 + 1], Is.EqualTo(together[i * 2]));
            Assert.That(apart[i * 2], Is.EqualTo(together[i * 2]));
            Assert.That(mono[i], Is.EqualTo(together[i * 2]));
            largest = MathF.Max(largest, MathF.Abs(apart[i * 2] - apart[i * 2 + 1]));
        }
        Assert.That(largest, Is.GreaterThan(0.3f));
    }

    [Test]
    public void TremoloSidesAreOppositeAt180Degrees([Values(LfoWaveform.Sine, LfoWaveform.Triangle, LfoWaveform.Square)] LfoWaveform waveform)
    {
        var effect = new TremoloEffect { StereoPhase = 180f, RateHz = 2f, Depth = 0.6f, Waveform = waveform };
        effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2));
        var buffer = new float[Rate * 2];
        Array.Fill(buffer, 1f);
        effect.Process(buffer);
        for (var i = Rate / 10; i < Rate; i++)
            Assert.That(buffer[i * 2] + buffer[i * 2 + 1], Is.EqualTo(1.4f).Within(1e-3f)); // (1 - 0.6) + 1
    }

    [Test]
    public void ChangingPingPongWhilePlayingDoesNotClick()
    {
        var delay = new DelayEffect { DelayMs = 50f, Feedback = 0.5f, Mix = 1f };
        delay.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2));
        var largest = 0f;
        var last = 0f;
        var block = new float[960];
        for (var n = 0; n < 200; n++)
        {
            delay.PingPong = n is >= 50 and < 125;
            Array.Fill(block, 0.5f);
            delay.Process(block);
            if (n > 40)
            {
                for (var i = 0; i < block.Length; i += 2)
                    largest = MathF.Max(largest, MathF.Abs(block[i + 1] - (i == 0 ? last : block[i - 1])));
            }
            last = block[^1];
            if (n == 124)
                Assert.That(block[0] - block[1], Is.GreaterThan(0.1f), "ping-pong starts on the left");
        }
        Assert.That(largest, Is.LessThan(0.005f));
        Assert.That(block[0], Is.EqualTo(block[1]).Within(1e-3f), "back in the middle");
    }
}

[TestFixture]
[Category("UnitTest")]
public class ModulationEffectsTests
{
    private static WaveFormat Mono => WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
    private static WaveFormat Stereo => WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    private static float[] Sine(int n, float amp = 0.5f)
    {
        var b = new float[n];
        for (var i = 0; i < n; i++)
            b[i] = amp * MathF.Sin(i * 0.1f);
        return b;
    }

    [Test]
    public void ChorusAltersSignalCleanly()
    {
        var fx = new ChorusEffect();
        fx.Configure(Mono);
        var input = Sine(4096);
        var buffer = (float[])input.Clone();
        fx.Process(buffer);

        var different = false;
        for (var i = 2048; i < buffer.Length; i++)
        {
            Assert.That(float.IsFinite(buffer[i]), Is.True);
            if (MathF.Abs(buffer[i] - input[i]) > 1e-4f)
                different = true;
        }
        Assert.That(different, Is.True);
    }

    [Test]
    public void FlangerRunsCleanly()
    {
        var fx = new FlangerEffect { Feedback = -0.4f };
        fx.Configure(Mono);
        var buffer = Sine(4096);
        fx.Process(buffer);
        foreach (var s in buffer)
            Assert.That(float.IsFinite(s), Is.True);
    }

    [Test]
    public void PhaserRunsCleanlyAndValidatesStages()
    {
        var fx = new PhaserEffect { Stages = 6 };
        fx.Configure(Mono);
        var buffer = Sine(4096);
        fx.Process(buffer);
        foreach (var s in buffer)
            Assert.That(float.IsFinite(s), Is.True);

        fx.Stages = 0;
        Assert.That(fx.Stages, Is.EqualTo(1));
        fx.Stages = 25;
        Assert.That(fx.Stages, Is.EqualTo(24));
    }

    [Test]
    public void TremoloModulatesAmplitude()
    {
        var fx = new TremoloEffect { Depth = 1f, RateHz = 20f };
        fx.Configure(Mono);

        var buffer = new float[9600];
        Array.Fill(buffer, 1f);
        fx.Process(buffer);

        float min = float.MaxValue, max = float.MinValue;
        foreach (var s in buffer)
        {
            min = MathF.Min(min, s);
            max = MathF.Max(max, s);
        }
        Assert.That(min, Is.LessThan(0.2f));
        Assert.That(max, Is.GreaterThan(0.8f));
    }

    [Test]
    public void TremoloAutoPanIsFiniteOnStereo()
    {
        var fx = new TremoloEffect { AutoPan = true, RateHz = 10f };
        fx.Configure(Stereo);

        var buffer = new float[4096];
        Array.Fill(buffer, 0.5f);
        fx.Process(buffer);

        foreach (var s in buffer)
            Assert.That(float.IsFinite(s), Is.True);
    }
}
