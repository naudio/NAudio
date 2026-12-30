using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Wave;
using NAudioGuitarRig.Engine;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class RigChainTests
{
    private static IEnumerable<RigFile> Amps => AmpCatalog.Amps;

    [Test]
    public void EmptyRigPassesTheGuitarToBothSides()
    {
        var chain = UnityChain();
        var input = Signals.Sine(440, 0.25, 5000); // longer than a block, and not a multiple of one
        var output = Render(chain, input, input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            Assert.That(output[i * 2], Is.EqualTo(input[i]).Within(1e-6));
            Assert.That(output[i * 2 + 1], Is.EqualTo(input[i]).Within(1e-6));
        }
    }

    [Test]
    public void BufferSizeDoesNotChangeTheSound()
    {
        var input = Signals.Sine(220, 0.1, 9600);
        var large = Render(LoadedChain(AmpCatalog.Amps[1]), input, 9600);
        var small = Render(LoadedChain(AmpCatalog.Amps[1]), input, 96);
        for (var i = 0; i < large.Length; i++)
            Assert.That(small[i], Is.EqualTo(large[i]).Within(1e-4), $"sample {i}");
    }

    [Test]
    public void KnobChangesWaitForTheAudioThread()
    {
        var drive = PedalCatalog.CreateDrive();
        var effect = (ScreamerEffect)drive.Effect;
        var chain = new RigChain([drive], []);
        chain.Begin(Signals.SampleRate);
        var before = effect.Drive;
        drive.Parameters[0].Value = 9f;
        Assert.That(effect.Drive, Is.EqualTo(before), "changed on the control thread");
        Assert.That(drive.Parameters[0].Value, Is.EqualTo(9f), "the knob should show the new value at once");
        Render(chain, new float[64], 64);
        Assert.That(effect.Drive, Is.EqualTo(0.9f).Within(1e-6));

        drive.Parameters[0].Value = 5f;
        chain.End();
        Assert.That(effect.Drive, Is.EqualTo(0.5f).Within(1e-6), "a change made just before stopping was lost");
    }

    [Test]
    public void MuteSilencesTheOutput()
    {
        var chain = new RigChain([], []);
        chain.Begin(Signals.SampleRate);
        var input = Signals.Sine(440, 0.25, 48000);
        Render(chain, input, 64);
        chain.Muted = true;
        var output = Render(chain, input, 64);
        Assert.That(Signals.Rms(output.AsSpan()[^9600..]), Is.LessThan(1e-4));
    }

    [Test]
    public void SwappingAnAmpFadesInsteadOfClicking()
    {
        // Swapping a pass-through for its inverse is the worst case: a jump of twice the level.
        var chain = UnityChain();
        var input = new float[9600];
        Array.Fill(input, 0.5f);
        Render(chain, input, 64);
        chain.Amp.Load(null, -1f);
        var output = Render(chain, input, 64);

        Assert.That(output[^1], Is.EqualTo(-0.5f).Within(1e-3), "the new amp was not swapped in");
        Assert.That(LargestStep(output), Is.LessThan(0.02));
        Assert.That(LargestStep([0.5f, 0.5f, -0.5f, -0.5f]), Is.EqualTo(1f), "the check should see a hard swap");
    }

    [Test]
    public void RecoversFromInvalidSamples()
    {
        var chain = new RigChain([PedalCatalog.CreateDrive()], [PedalCatalog.CreateDelay(), PedalCatalog.CreateReverb()]);
        chain.Begin(Signals.SampleRate);
        var input = Signals.Sine(440, 0.1, 48000);
        input[1000] = float.NaN;
        var output = Render(chain, input, 64);
        Assert.That(output.All(float.IsFinite));
        Assert.That(Signals.Rms(output.AsSpan()[^9600..]), Is.GreaterThan(0.001), "the rig stayed silent afterwards");
    }

    [Test]
    public void ProcessingDoesNotAllocate()
    {
        var chain = LoadedChain(AmpCatalog.Amps[0]);
        var input = Signals.Sine(220, 0.1, 64);
        var output = new float[128];
        for (var i = 0; i < 200; i++)
            chain.Process(input, output);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
            chain.Process(input, output);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void BundledAmpsHaveSimilarLevels([ValueSource(nameof(Amps))] RigFile amp)
    {
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        Assert.That(sampleRate, Is.EqualTo(Signals.SampleRate));
        var chain = LoadedChain(amp, pedals: false);
        var output = Render(chain, recording[..(5 * sampleRate)], 64);
        var level = Signals.Decibels(Signals.Rms(output));
        TestContext.Out.WriteLine($"{amp.Label}: {level:F1} dB RMS, peak {Signals.Decibels(output.Max(Math.Abs)):F1} dB");
        Assert.That(level, Is.InRange(-27, -21));
        Assert.That(output.Max(Math.Abs), Is.LessThan(1f));
    }

    [Test]
    public void DefaultLevelsLeaveHeadroomWithEveryPedalOn([ValueSource(nameof(Amps))] RigFile amp)
    {
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        var output = Render(LoadedChain(amp), recording[..(5 * sampleRate)], 64);
        var peak = output.Max(Math.Abs);
        TestContext.Out.WriteLine($"{amp.Label}: peak {Signals.Decibels(peak):F1} dB");
        Assert.That(peak, Is.LessThan(1f));
    }

    [Test]
    public void DefaultAmpIsClean()
    {
        Assert.That(Distortion(AmpCatalog.Amps[0]), Is.LessThan(0.02));
        Assert.That(Distortion(AmpCatalog.Amps[1]), Is.GreaterThan(0.1), "the check should see a driven amp");

        static double Distortion(RigFile file)
        {
            var amp = AmpCatalog.LoadAmp(file);
            amp.Effect.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
            var signal = Signals.Sine(200, 0.2, 96000);
            amp.Effect.Process(signal);
            var harmonics = Enumerable.Range(2, 9).Sum(n => Math.Pow(Signals.Amplitude(signal, 200 * n), 2));
            return Math.Sqrt(harmonics) / Signals.Amplitude(signal, 200);
        }
    }

    [Test]
    public void RecordingLoopsThroughTheRig()
    {
        var chain = UnityChain();
        var source = new RecordingSource(chain, [0.1f, 0.2f, 0.3f], Signals.SampleRate);
        var buffer = new float[10];
        Assert.That(source.Read(buffer), Is.EqualTo(10));
        Assert.That(buffer, Is.EqualTo(new[] { 0.1f, 0.1f, 0.2f, 0.2f, 0.3f, 0.3f, 0.1f, 0.1f, 0.2f, 0.2f }).Within(1e-6));
    }

    [Test]
    public void ReportsTheCostOfTheWholeRig()
    {
        // Prints the load for reference. Only a gross regression fails, as CI machines vary.
        var chain = LoadedChain(AmpCatalog.Amps[0]);
        var meter = new PerformanceMeter(checkArrival: false);
        var input = Signals.Sine(220, 0.1, 64);
        var output = new float[128];
        for (var i = 0; i < 3000; i++)
        {
            if (i == 1000)
                meter.TakeLoad();
            meter.Begin();
            chain.Process(input, output);
            meter.End(64, Signals.SampleRate);
        }
        var (average, worst) = meter.TakeLoad();
        TestContext.Out.WriteLine($"64-sample blocks: {average:P1} of one core on average, {worst:P1} at worst");
        Assert.That(average, Is.LessThan(1.0));
    }

    /// <summary>A rig with nothing in it, and the master volume at 0 dB.</summary>
    private static RigChain UnityChain()
    {
        var chain = new RigChain([], []);
        chain.MasterGain.Value = 0f;
        chain.Begin(Signals.SampleRate);
        return chain;
    }

    private static RigChain LoadedChain(RigFile amp, bool pedals = true)
    {
        var chain = pedals
            ? new RigChain([PedalCatalog.CreateDrive()], [PedalCatalog.CreateDelay(), PedalCatalog.CreateReverb()])
            : new RigChain([], []);
        var loaded = AmpCatalog.LoadAmp(amp);
        chain.Amp.Load(loaded.Effect, loaded.Gain);
        chain.Cabinet.Load(AmpCatalog.LoadCabinet(AmpCatalog.Cabinets[0].Path));
        chain.Begin(Signals.SampleRate);
        return chain;
    }

    private static float[] Render(RigChain chain, float[] input, int bufferFrames)
    {
        var output = new float[input.Length * 2];
        for (var i = 0; i < input.Length; i += bufferFrames)
        {
            var frames = Math.Min(bufferFrames, input.Length - i);
            chain.Process(input.AsSpan(i, frames), output.AsSpan(i * 2, frames * 2));
        }
        return output;
    }

    private static float LargestStep(float[] stereo)
    {
        var largest = 0f;
        for (var i = 2; i < stereo.Length; i++)
            largest = Math.Max(largest, Math.Abs(stereo[i] - stereo[i - 2]));
        return largest;
    }
}
