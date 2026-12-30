using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NAudioDrumMachine.Engine;
using NUnit.Framework;

namespace NAudioDrumMachine.Tests;

[TestFixture]
public class DrumMachineTests
{
    private const int SampleRate = 48000;
    // The limiter looks ahead by a millisecond, so everything comes out that much later.
    private const int Latency = 48;
    private const double Silence = 1e-9;

    [Test]
    public void AHitPlaysThePadsSound()
    {
        var machine = Create(Constant(0.5f, 1000));
        machine.Hit(0, 127);
        var output = Render(machine, 2000);
        Assert.That(output[Latency - 1], Is.Zero.Within(Silence));
        Assert.That(output[Latency + 1], Is.EqualTo(0.5).Within(0.001));
        Assert.That(output[Latency + 900], Is.EqualTo(0.5).Within(0.001));
        Assert.That(output[(Latency + 1000)..], Is.All.EqualTo(0).Within(Silence));
        Assert.That(machine.HitCount(0), Is.EqualTo(1));
        Assert.That(machine.HitCount(1), Is.Zero);
    }

    [Test]
    public void SofterHitsAreQuieter()
    {
        Assert.That(PeakOf(p => { }, velocity: 64), Is.EqualTo(0.5 * 64 * 64 / (127.0 * 127)).Within(0.001));
    }

    [Test]
    public void ThePatternPlaysOnTheRightSamples()
    {
        var machine = Create(Constant(0.5f, 100));
        machine.Pattern.SetRow(0, "X...X.........X.");
        machine.Play();
        var output = Render(machine, SampleRate * 4, 441); // two bars at 120 BPM
        Assert.That(Onsets(output), Is.EqualTo(new[] { 0, 24000, 84000, 96000, 120000, 180000 }));
    }

    [Test]
    public void StopLetsSoundsRingAndPlayStartsAgainFromTheTop()
    {
        var machine = Create(Constant(0.5f, 3000));
        machine.Pattern.SetRow(0, "X.X.X.X.X.X.X.X.");
        machine.Play();
        Render(machine, 1000);
        machine.Stop();
        var stopped = Render(machine, 20000);
        Assert.That(stopped[1500], Is.EqualTo(0.5).Within(0.001), "still ringing");
        Assert.That(Onsets(stopped[3000..]), Is.Empty);
        Assert.That(machine.CurrentStep, Is.EqualTo(-1));
        machine.Play();
        Assert.That(Onsets(Render(machine, 5000)), Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void AHitChokesOthersInItsGroup()
    {
        var machine = Create(Constant(0.25f, 40000), Constant(0f, 40000));
        machine.Hit(0, 127);
        Render(machine, 4800);
        machine.Hit(1, 127);
        Assert.That(Render(machine, 9600)[^1], Is.EqualTo(0.25).Within(0.001), "not in a group");

        machine.Pads[0].ChokeGroup = machine.Pads[1].ChokeGroup = 2;
        machine.Hit(1, 127);
        var choked = Render(machine, 4800);
        Assert.That(choked[Latency + 480], Is.LessThan(0.01));
        Assert.That(choked[^1], Is.Zero.Within(Silence));
        Assert.That(LargestJump(choked), Is.LessThan(0.005), "it should fade, not click");
    }

    [Test]
    public void PitchChangesTheSpeed()
    {
        var machine = Create(Sine(1000, 1));
        machine.Pads[0].PitchSemitones = 12;
        machine.Hit(0, 127);
        var output = Render(machine, SampleRate);
        Assert.That(Level(output[1000..11000], 2000), Is.EqualTo(0.5).Within(0.01));
        Assert.That(output[(SampleRate / 2 + 200)..], Is.All.EqualTo(0).Within(1e-4), "half as long");
    }

    [Test]
    public void SoundsAtOtherSampleRatesPlayAtTheRightPitch()
    {
        var sine = Enumerable.Range(0, 44100).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * i / 44100))).ToArray();
        var machine = Create(DrumSound.FromSamples("Sine", 44100, sine));
        machine.Hit(0, 127);
        Assert.That(Level(Render(machine, SampleRate)[1000..11000], 1000), Is.EqualTo(0.5).Within(0.01));
    }

    [Test]
    public void FiltersRemoveLowsAndHighs()
    {
        Assert.That(LevelOf(200, p => { }), Is.EqualTo(0.5).Within(0.001));
        Assert.That(LevelOf(200, p => p.LowCut = 2000), Is.LessThan(0.01));
        Assert.That(LevelOf(200, p => p.HighCut = 2000), Is.EqualTo(0.5).Within(0.01));
        Assert.That(LevelOf(10000, p => p.HighCut = 1000), Is.LessThan(0.01));
        Assert.That(LevelOf(10000, p => p.LowCut = 1000), Is.EqualTo(0.5).Within(0.01));

        static double LevelOf(double hz, Action<DrumPad> change)
        {
            var machine = Create(Sine(hz, 1));
            change(machine.Pads[0]);
            machine.Hit(0, 127);
            return Level(Render(machine, SampleRate)[24000..34000], hz);
        }
    }

    [Test]
    public void DecayFallsBySixtyDecibelsInItsTime()
    {
        var machine = Create(Constant(0.5f, SampleRate));
        machine.Pads[0].DecaySeconds = 0.5f;
        machine.Hit(0, 127);
        var output = Render(machine, SampleRate);
        Assert.That(output[Latency + 12000], Is.EqualTo(0.5 * Math.Pow(10, -1.5)).Within(0.001));
        Assert.That(output[Latency + 24000], Is.EqualTo(0.0005).Within(0.0001));
        Assert.That(output[^1], Is.Zero.Within(Silence));
    }

    [Test]
    public void AttackFadesIn()
    {
        var machine = Create(Constant(0.5f, SampleRate));
        machine.Pads[0].AttackSeconds = 0.1f;
        machine.Hit(0, 127);
        var output = Render(machine, 9600);
        Assert.That(output[Latency + 100], Is.LessThan(0.05));
        Assert.That(output[Latency + 4900], Is.EqualTo(0.5).Within(0.01));
    }

    [Test]
    public void PanMovesTheSound()
    {
        var machine = Create(Constant(0.25f, SampleRate));
        machine.Pads[0].Pan = -1;
        machine.Hit(0, 127);
        var stereo = RenderStereo(machine, 4800, 480);
        Assert.That(stereo[^2], Is.EqualTo(0.25 * Math.Sqrt(2)).Within(0.001));
        Assert.That(stereo[^1], Is.Zero.Within(1e-6));
    }

    [Test]
    public void StereoSoundsStayStereo()
    {
        var machine = Create(DrumSound.FromSamples("Stereo", SampleRate, Values(0.1f, 9600), Values(0.3f, 9600)));
        machine.Hit(0, 127);
        var stereo = RenderStereo(machine, 4800, 480);
        Assert.That(stereo[^2], Is.EqualTo(0.1).Within(0.001));
        Assert.That(stereo[^1], Is.EqualTo(0.3).Within(0.001));
    }

    [Test]
    public void TurningLevelWhileASoundRingsDoesNotClick()
    {
        var machine = Create(Constant(0.25f, SampleRate));
        machine.Hit(0, 127);
        Render(machine, 4800);
        machine.Pads[0].LevelDb = -6;
        var output = Render(machine, 4800);
        Assert.That(output[^1], Is.EqualTo(0.25 * Math.Pow(10, -0.3)).Within(0.001));
        Assert.That(LargestJump(output), Is.LessThan(0.005));
    }

    [Test]
    public void ManyHitsAtOnceStayUnderFullScale()
    {
        var machine = new DrumMachine(DrumKit.CreatePads(), SampleRate) { Tempo = 300 };
        for (var pad = 0; pad < 16; pad++)
            machine.Pattern.SetRow(pad, "XXXXXXXXXXXXXXXX");
        machine.Play();
        var output = RenderStereo(machine, SampleRate * 5, 480);
        Assert.That(output.Max(Math.Abs), Is.InRange(0.5, 1.0));
    }

    [Test]
    public void DoesNotAllocateWhilePlaying()
    {
        var machine = new DrumMachine(DrumKit.CreatePads(), SampleRate);
        PresetPatterns.Demo[0].LoadInto(machine.Pattern);
        machine.Play();
        var buffer = new float[960];
        for (var i = 0; i < 300; i++)
            machine.Read(buffer);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            machine.Tempo = 100 + i % 50;
            machine.Read(buffer);
        }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void TheBuiltInKitIsComplete()
    {
        var pads = DrumKit.CreatePads();
        Assert.That(pads.Select(p => p.Number), Is.EqualTo(Enumerable.Range(1, 16)));
        Assert.That(pads.Select(p => p.Note), Is.EqualTo(Enumerable.Range(DrumKit.FirstNote, 16)));
        Assert.That(pads.Select(p => p.Sound.Name), Is.Unique);
        foreach (var pad in pads)
        {
            var data = pad.Sound.Left.Data;
            Assert.That(data, Has.None.NaN, pad.Sound.Name);
            Assert.That(data.Max(Math.Abs), Is.InRange(0.3, 0.96), pad.Sound.Name);
            Assert.That(data[^2000..].Max(Math.Abs), Is.LessThan(data.Max(Math.Abs) * 0.05), $"{pad.Sound.Name} should have died away");
        }
    }

    [Test]
    public void LoadsAWavFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".wav");
        try
        {
            using (var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 2)))
            {
                for (var i = 0; i < 60000; i++)
                {
                    writer.WriteSample(0.25f);
                    writer.WriteSample(-0.5f);
                }
            }
            var sound = DrumSound.Load(path);
            Assert.That(sound.Name, Is.EqualTo(Path.GetFileNameWithoutExtension(path)));
            Assert.That((sound.SampleRate, sound.Frames), Is.EqualTo((44100, 60000)));
            Assert.That(sound.Left.Data[50000], Is.EqualTo(0.25).Within(0.001));
            Assert.That(sound.Right!.Data[50000], Is.EqualTo(-0.5).Within(0.001));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void AnEmptySoundIsRefused() =>
        Assert.Throws<InvalidDataException>(() => DrumSound.FromSamples("Empty", SampleRate, []));

    private static DrumMachine Create(params DrumSound[] sounds) => new(
        [.. Enumerable.Range(0, 16).Select(i => new DrumPad(i + 1, 36 + i, i < sounds.Length ? sounds[i] : Constant(0, 1)))], SampleRate);

    private static double PeakOf(Action<DrumPad> change, int velocity)
    {
        var machine = Create(Constant(0.5f, 1000));
        change(machine.Pads[0]);
        machine.Hit(0, velocity);
        return Render(machine, 900).Max();
    }

    private static float[] Values(float value, int frames)
    {
        var data = new float[frames];
        Array.Fill(data, value);
        return data;
    }

    private static DrumSound Constant(float value, int frames) => DrumSound.FromSamples("Constant", SampleRate, Values(value, frames));

    private static DrumSound Sine(double hz, double seconds) => DrumSound.FromSamples("Sine", SampleRate,
        [.. Enumerable.Range(0, (int)(seconds * SampleRate)).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * hz * i / SampleRate)))]);

    /// <summary>The left channel.</summary>
    private static float[] Render(DrumMachine machine, int frames, int buffer = 480)
    {
        var stereo = RenderStereo(machine, frames, buffer);
        return [.. Enumerable.Range(0, frames).Select(i => stereo[i * 2])];
    }

    private static float[] RenderStereo(DrumMachine machine, int frames, int buffer)
    {
        var output = new float[frames * 2];
        for (var i = 0; i < output.Length; i += buffer * 2)
        {
            var block = output.AsSpan(i, Math.Min(buffer * 2, output.Length - i));
            Assert.That(machine.Read(block), Is.EqualTo(block.Length));
        }
        return output;
    }

    /// <summary>Where the sound starts from silence, without the limiter's delay.</summary>
    private static List<int> Onsets(float[] output)
    {
        var result = new List<int>();
        for (var i = 0; i < output.Length; i++)
        {
            if (Math.Abs(output[i]) > Silence && (i == 0 || Math.Abs(output[i - 1]) <= Silence))
                result.Add(i - Latency);
        }
        return result;
    }

    private static double LargestJump(float[] output) => Enumerable.Range(1, output.Length - 1).Max(i => Math.Abs(output[i] - output[i - 1]));

    private static double Level(float[] output, double hz)
    {
        double re = 0, im = 0;
        for (var i = 0; i < output.Length; i++)
        {
            re += output[i] * Math.Cos(2 * Math.PI * hz * i / SampleRate);
            im += output[i] * Math.Sin(2 * Math.PI * hz * i / SampleRate);
        }
        return 2 * Math.Sqrt(re * re + im * im) / output.Length;
    }
}
