using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using NAudio.Effects;
using NAudio.Wave;
using NAudioGuitarRig.Engine;
using NAudioSamples.Shared;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

[TestFixture]
public class PedalBoardTests
{
    private static IEnumerable<string> PedalNames => PedalCatalog.Names;

    private static IEnumerable<string> PresetNames => RigPreset.BuiltIn.Select(p => p.Name);

    [Test]
    public void EveryPedalWorksInMonoAndStereoAtAnyKnobPosition([ValueSource(nameof(PedalNames))] string name)
    {
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        foreach (var channels in new[] { 1, 2 })
        {
            foreach (var position in new[] { 0f, 0.5f, 1f })
            {
                var pedal = PedalCatalog.Create(name);
                pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels));
                foreach (var knob in pedal.Parameters)
                    knob.Value = knob.Minimum + position * (knob.Maximum - knob.Minimum);
                var signal = recording[..(sampleRate * 2)];
                for (var i = 0; i < signal.Length; i += 128)
                    pedal.Process(signal.AsSpan(i, 128));
                Assert.That(signal.All(float.IsFinite));
                Assert.That(signal.Max(Math.Abs), Is.LessThan(4f), $"{channels} channels, knobs at {position:P0}");
            }
        }
    }

    [Test]
    public void PresetsNoticeWhenAPedalHasChanged([ValueSource(nameof(PresetNames))] string name)
    {
        var preset = RigPreset.BuiltIn.First(p => p.Name == name);
        foreach (var state in preset.BeforeAmp.Concat(preset.AfterAmp))
        {
            var pedal = PedalCatalog.Create(state)!;
            Assert.That(state.Matches(pedal), $"{state.Name} as loaded");
            Assert.That(JsonSerializer.Deserialize<PedalState>(JsonSerializer.Serialize(pedal.GetState()))!.Matches(pedal), $"{state.Name} as saved");
            foreach (var knob in pedal.Parameters)
            {
                var original = knob.Value;
                var step = knob.Kind == EffectParameterKind.Toggle ? 1f : 0.02f * (knob.Maximum - knob.Minimum); // one arrow key press
                knob.Value = original + (original + step > knob.Maximum ? -step : step);
                Assert.That(state.Matches(pedal), Is.False, $"{state.Name} {knob.Name}");
                knob.Value = original;
            }
            pedal.IsOn = !pedal.IsOn;
            Assert.That(state.Matches(pedal), Is.False, $"{state.Name} switched");
        }
    }

    [Test]
    public void SwitchingAPedalOnKeepsASimilarLevel([ValueSource(nameof(PedalNames))] string name)
    {
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        var signal = recording[..(sampleRate * 5 / 128 * 128)];
        var before = Signals.Rms(signal);
        var pedal = PedalCatalog.Create(name);
        pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        for (var i = 0; i < signal.Length; i += 128)
            pedal.Process(signal.AsSpan(i, 128));
        var change = Signals.Decibels(Signals.Rms(signal) / before);
        TestContext.Out.WriteLine($"{name}: {change:+0.0;-0.0} dB");
        Assert.That(change, Is.InRange(-5, 7));
    }

    [Test]
    public void TurningAKnobDoesNotClick([ValueSource(nameof(PedalNames))] string name)
    {
        foreach (var knob in PedalCatalog.Create(name).Parameters.Where(p => p.Kind == EffectParameterKind.Continuous).Select(p => p.Name))
        {
            // Some positions are rougher than others, as more drive makes sharper corners.
            var steady = Enumerable.Range(0, 5).Max(i => Roughness(name, knob, i / 4f, 0f));
            var turned = Roughness(name, knob, null, 0.02f); // about what one mouse movement does
            TestContext.Out.WriteLine($"{name} {knob}: {steady:F5} steady, {turned:F5} turning");
            Assert.That(turned, Is.LessThan(Math.Max(steady * 1.5, 0.0012)), knob);
        }
        Assert.That(Bend([0f, 0f, 0.1f, 0.1f]), Is.EqualTo(0.1).Within(1e-6), "the check should see a step");

        // Turns the knob up in small steps while a low note plays.
        static double Roughness(string name, string knob, float? position, float step)
        {
            var pedal = PedalCatalog.Create(name);
            var parameter = pedal.Parameters.First(p => p.Name == knob);
            if (position is { } start)
                parameter.Value = parameter.Minimum + start * (parameter.Maximum - parameter.Minimum);
            pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
            var signal = Signals.Sine(110, 0.1, 48000);
            for (var i = 0; i < signal.Length; i += 64)
            {
                if (i >= 24000 && i / 64 % 12 == 0)
                    parameter.Value += step * (parameter.Maximum - parameter.Minimum);
                pedal.Process(signal.AsSpan(i, Math.Min(64, signal.Length - i)));
            }
            return Bend(signal.AsSpan(20000));
        }

        static double Bend(ReadOnlySpan<float> signal)
        {
            var largest = 0f;
            for (var i = 2; i < signal.Length; i++)
                largest = Math.Max(largest, Math.Abs(signal[i] - 2 * signal[i - 1] + signal[i - 2]));
            return largest;
        }
    }

    [Test]
    public void StereoSwitchSpreadsTheSoundWithoutAClick([Values("Amber Phase", "Aqua Chorus", "Crimson Trem", "Blue Echo", "Rust Tape", "Cocoa Bucket")] string name)
    {
        var pedal = PedalCatalog.Create(name);
        var stereo = pedal.Parameters.Single(p => p.Name == PedalCatalog.StereoName);
        Assert.That(stereo.Value, Is.Zero);
        pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 2));
        const int second = Signals.SampleRate;
        var signal = Signals.Sine(110, 0.1, second * 9).SelectMany(x => new[] { x, x }).ToArray();
        for (var i = 0; i < signal.Length; i += 128)
        {
            if (i == (second * 3 + 128) / 64 * 128) // near a peak of the note, where a sudden change would show most
                stereo.Value = 1f;
            if (i == (second * 6 + 128) / 64 * 128)
                stereo.Value = 0f;
            pedal.Process(signal.AsSpan(i, 128));
        }
        // A steady note makes the echoes of either pattern similar in level, but not in timing.
        var before = Difference(0, 3);
        var during = Difference(3, 6);
        TestContext.Out.WriteLine($"{name}: sides differ by {during:F4}, roughness {Bend(0, 3):F5} before and {Bend(3, 9):F5} after");
        Assert.That(before, Is.Zero, "off is the same on both sides");
        Assert.That(during, Is.GreaterThan(0.01));
        Assert.That(Bend(3, 9), Is.LessThan(Math.Max(Bend(1, 3) * 1.5, 0.0004)), "it clicked");

        double Difference(int from, int to) =>
            Enumerable.Range(from * second, (to - from) * second).Max(i => Math.Abs(signal[i * 2] - signal[i * 2 + 1]));

        double Bend(int from, int to) => Enumerable.Range(from * second * 2 + 4, (to - from) * second * 2 - 4)
            .Max(i => Math.Abs(signal[i] - 2 * signal[i - 2] + signal[i - 4]));
    }

    [Test]
    public void GlidesArriveAndThenRest()
    {
        var steps = 0;
        var pedal = PedalCatalog.Create("Rust Tape");
        pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
        pedal.Parameters.Single(p => p.Name == "Time").Value = 600f;
        Assert.That(((VintageDelayEffect)pedal.Effect).DelayMs, Is.EqualTo(360f), "jumped");
        pedal.Process(new float[Signals.SampleRate * 2]);
        Assert.That(((VintageDelayEffect)pedal.Effect).DelayMs, Is.EqualTo(600f));

        var glide = new Glide(0f, 20, _ => steps++);
        glide.Configure(Signals.SampleRate);
        glide.Target = 1f;
        while (glide.Step() && steps < Signals.SampleRate)
        {
        }
        Assert.That(steps, Is.InRange(1000, Signals.SampleRate / 2));
    }

    [Test]
    public void VibratoWobblesThePitch()
    {
        var pedal = PedalCatalog.CreateVibrato();
        pedal.Configure(WaveFormat.CreateIeeeFloatWaveFormat(Signals.SampleRate, 1));
        var signal = Signals.Sine(1000, 0.1, 96000);
        pedal.Process(signal);
        // Vibrato turns a steady tone into one with sidebands at the wobble rate.
        Assert.That(Signals.Amplitude(signal, 1005), Is.GreaterThan(0.01));
        Assert.That(Signals.Amplitude(Signals.Sine(1000, 0.1, 96000), 1005), Is.LessThan(1e-6));
    }

    [Test]
    public void ReorderingWhilePlayingFadesAndKeepsThePedalsRunning()
    {
        var first = new RigPedal("A", new Offset(0.1f));
        var second = new RigPedal("B", new Gain(3f));
        var chain = new RigChain([first, second], []);
        chain.MasterGain.Value = 0f;
        chain.Begin(Signals.SampleRate);
        var output = Play(chain, 9600);
        Assert.That(output[^1], Is.EqualTo(0.6f).Within(1e-3)); // (0.1 + 0.1) x 3

        chain.SetPedals([second, first], []);
        output = Play(chain, 9600);
        Assert.That(output[^1], Is.EqualTo(0.4f).Within(1e-3)); // 0.1 x 3 + 0.1
        Assert.That(LargestStep(output), Is.LessThan(0.02));
        Assert.That(((Offset)first.Effect).TimesConfigured, Is.EqualTo(1), "moving a pedal restarted it");
    }

    [Test]
    public void PedalsCanBeAddedAndRemovedWhilePlaying()
    {
        var chain = new RigChain([], []);
        chain.MasterGain.Value = 0f;
        chain.Begin(Signals.SampleRate);
        Play(chain, 960);
        var pedal = PedalCatalog.CreateTremolo();
        chain.SetPedals([], [pedal]);
        pedal.Parameters[1].Value = 10f;
        var output = Play(chain, 48000);
        Assert.That(((TremoloEffect)pedal.Effect).Depth, Is.EqualTo(1f), "its knobs aren't connected");
        Assert.That(output.AsSpan(48000).ToArray().Min(), Is.LessThan(0.01f), "the tremolo isn't heard");
        chain.SetPedals([], []);
        output = Play(chain, 48000);
        Assert.That(output.AsSpan(48000).ToArray().Min(), Is.EqualTo(0.1f).Within(1e-3), "the tremolo is still heard");
    }

    [Test]
    public void RefusesAPedalInTwoPlaces()
    {
        var pedal = PedalCatalog.CreateDrive();
        Assert.Throws<ArgumentException>(() => _ = new RigChain([pedal], [pedal]));
        var chain = new RigChain([pedal], []);
        Assert.Throws<ArgumentException>(() => chain.SetPedals([], [pedal]));
    }

    [Test]
    public void RearrangingFromAnotherThreadIsSafe()
    {
        var chain = new RigChain([], []);
        chain.Begin(Signals.SampleRate);
        var stop = false;
        Exception? failure = null;
        var invalid = 0;
        var audio = new Thread(() =>
        {
            try
            {
                var input = Signals.Sine(220, 0.1, 64);
                var output = new float[128];
                while (!Volatile.Read(ref stop))
                {
                    chain.Process(input, output);
                    if (!output.All(float.IsFinite))
                        invalid++;
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        audio.Start();
        var random = new Random(1);
        for (var i = 0; i < 300; i++)
        {
            var names = PedalCatalog.Names.OrderBy(_ => random.Next()).ToArray();
            var before = names[..random.Next(4)].Select(PedalCatalog.Create).ToList();
            var after = names[4..(4 + random.Next(4))].Select(PedalCatalog.Create).ToList();
            chain.SetPedals(before, after);
            foreach (var knob in before.Concat(after).SelectMany(p => p.Parameters))
                knob.Value = knob.Minimum + (float)random.NextDouble() * (knob.Maximum - knob.Minimum);
            before.Reverse();
            chain.SetPedals(before, after);
            Thread.Sleep(2);
        }
        Volatile.Write(ref stop, true);
        audio.Join();
        Assert.That(failure, Is.Null);
        Assert.That(invalid, Is.Zero);
    }

    [Test]
    public void SilenceIsNoSlowerThanPlaying()
    {
        // The slowest kind of silence: digital zeros, after every pedal has been ringing.
        var names = PedalCatalog.Names.ToArray();
        for (var first = 0; first < names.Length; first += 4)
        {
            var group = names.Skip(first).Take(4).ToArray();
            var chain = new RigChain([.. group.Select(PedalCatalog.Create)], [.. group.Select(PedalCatalog.Create)]);
            var amp = AmpCatalog.LoadAmp(AmpCatalog.Amps[0]);
            chain.Amp.Load(amp.Effect, amp.Gain);
            chain.Begin(Signals.SampleRate);
            var playing = Time(chain, Signals.Sine(220, 0.1, 24000));
            var output = new float[Signals.SampleRate * 2];
            for (var i = 0; i < 10; i++)
                chain.Process(new float[Signals.SampleRate], output);
            var silent = Time(chain, new float[24000]);
            TestContext.Out.WriteLine($"{string.Join(", ", group)}: {playing / 5:F1}% of a core playing, {silent / 5:F1}% in silence");
            Assert.That(silent, Is.LessThan(playing * 1.5));
        }

        static double Time(RigChain chain, float[] input) // the best time in milliseconds for half a second of audio
        {
            var output = new float[input.Length * 2];
            var best = double.MaxValue;
            for (var i = 0; i < 6; i++)
            {
                var start = System.Diagnostics.Stopwatch.GetTimestamp();
                chain.Process(input, output);
                best = Math.Min(best, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            return best;
        }
    }

    [Test]
    public void PedalStateSurvivesACopyAndJson()
    {
        foreach (var name in PedalCatalog.Names)
        {
            var pedal = PedalCatalog.Create(name);
            pedal.IsOn = false;
            foreach (var knob in pedal.Parameters)
                knob.Value = knob.Minimum + 0.7f * (knob.Maximum - knob.Minimum);
            var state = JsonSerializer.Deserialize<PedalState>(JsonSerializer.Serialize(pedal.GetState()))!;
            var copy = PedalCatalog.Create(state)!;
            Assert.That(copy.IsOn, Is.False);
            foreach (var (a, b) in pedal.Parameters.Zip(copy.Parameters))
                Assert.That(b.Value, Is.EqualTo(a.Value).Within(1e-3 * (a.Maximum - a.Minimum)), $"{name} {a.Name}");
        }
        Assert.That(PedalCatalog.Create(new PedalState("Unheard Of", true)), Is.Null);
        Assert.That(PedalCatalog.Create(new PedalState("Jade Drive", true, new Dictionary<string, float> { ["Drive"] = 99f }))!.Parameters[0].Value, Is.EqualTo(10f));
    }

    [Test]
    public void BuiltInPresetsAreCompleteAndSafe([ValueSource(nameof(PresetNames))] string name)
    {
        var preset = RigPreset.BuiltIn.First(p => p.Name == name);
        foreach (var state in preset.BeforeAmp.Concat(preset.AfterAmp))
        {
            var knobs = PedalCatalog.Create(state)!.Parameters.ToDictionary(p => p.Name);
            foreach (var (knob, value) in state.Knobs!)
                Assert.That(value, Is.InRange(knobs[knob].Minimum, knobs[knob].Maximum), $"{state.Name} {knob}");
        }
        var amp = AmpCatalog.LoadAmp(AmpCatalog.Amps.First(a => a.Key == preset.Amp));
        var chain = new RigChain([.. preset.BeforeAmp.Select(p => PedalCatalog.Create(p)!)], [.. preset.AfterAmp.Select(p => PedalCatalog.Create(p)!)]);
        chain.Amp.Load(amp.Effect, amp.Gain);
        chain.Cabinet.Load(AmpCatalog.LoadCabinet(AmpCatalog.Cabinets.First(c => c.Key == preset.Cabinet).Path));
        var (recording, sampleRate) = RecordingSource.LoadWav(AmpCatalog.DemoRecording);
        chain.Begin(sampleRate);
        var output = new float[sampleRate * 10];
        chain.Process(recording.AsSpan(0, sampleRate * 5), output);
        var level = Signals.Decibels(Signals.Rms(output));
        var peak = Signals.Decibels(output.Max(Math.Abs));
        TestContext.Out.WriteLine($"{name}: {level:F1} dB RMS, peak {peak:F1} dB");
        Assert.That(level, Is.InRange(-29, -19));
        Assert.That(peak, Is.LessThan(-1));
    }

    [Test]
    public void PresetsKeepTheAmpTone()
    {
        var chain = new RigChain([], []);
        chain.Begin(Signals.SampleRate);
        chain.AmpTone.Parameters[2].Value = 8f;
        var preset = RigPreset.BuiltIn[0] with { AmpTone = chain.AmpTone.GetState() };
        var copy = JsonSerializer.Deserialize<RigPreset>(JsonSerializer.Serialize(preset))!;
        Assert.That(copy.GetAmpTone().Matches(chain.AmpTone));

        // Saved before there were tone controls, so it has nothing about them.
        var old = JsonSerializer.Deserialize<RigPreset>("""{"Name":"Old","BeforeAmp":[],"AfterAmp":[],"Amp":"Crystal Clean","Cabinet":"No cabinet"}""")!;
        Assert.That(old.GetAmpTone().Matches(chain.AmpTone), Is.False);
        chain.AmpTone.SetState(old.GetAmpTone());
        Assert.That(old.GetAmpTone().Matches(chain.AmpTone));

        chain.AmpTone.Parameters[0].Value = 10f;
        var input = Signals.Sine(50, 0.05, Signals.SampleRate * 2);
        var output = new float[input.Length * 2];
        chain.MasterGain.Value = 0f;
        chain.Process(input, output);
        Assert.That(output.AsSpan(input.Length).ToArray().Max(), Is.GreaterThan(0.15f), "the knob isn't connected to the rig");
    }

    [Test]
    public void PresetsAreStoredSafely()
    {
        var folder = Path.Combine(Path.GetTempPath(), "NAudioGuitarRig-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(folder, "presets.json");
            var store = new PresetStore(path);
            Assert.That(store.Load(), Is.Empty);
            store.Save(RigPreset.BuiltIn[1] with { Name = "Mine" });
            store.Save(RigPreset.BuiltIn[2] with { Name = "Other" });
            store.Save(RigPreset.BuiltIn[3] with { Name = "MINE" });
            var loaded = new PresetStore(path).Load();
            Assert.That(loaded.Select(p => p.Name), Is.EqualTo(new[] { "MINE", "Other" }));
            Assert.That(JsonSerializer.Serialize(loaded[0]), Is.EqualTo(JsonSerializer.Serialize(RigPreset.BuiltIn[3] with { Name = "MINE" })));
            store.Delete("mine");
            Assert.That(store.Load().Single().Name, Is.EqualTo("Other"));

            File.WriteAllText(path, "[{ broken");
            store.Save(RigPreset.BuiltIn[1] with { Name = "New" });
            Assert.That(store.Load().Single().Name, Is.EqualTo("New"));
            var damaged = Directory.GetFiles(folder, "*.damaged*").Single();
            Assert.That(File.ReadAllText(damaged), Is.EqualTo("[{ broken"), "the damaged file should be kept");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Plays a constant 0.1, which shows every gain change.</summary>
    private static float[] Play(RigChain chain, int frames)
    {
        var input = new float[frames];
        Array.Fill(input, 0.1f);
        var output = new float[frames * 2];
        for (var i = 0; i < frames; i += 64)
            chain.Process(input.AsSpan(i, 64), output.AsSpan(i * 2, 128));
        return output;
    }

    private static float LargestStep(float[] stereo)
    {
        var largest = 0f;
        for (var i = 2; i < stereo.Length; i++)
            largest = Math.Max(largest, Math.Abs(stereo[i] - stereo[i - 2]));
        return largest;
    }

    private sealed class Offset : AudioEffect
    {
        private readonly float amount;

        public Offset(float amount)
        {
            this.amount = amount;
        }

        public int TimesConfigured { get; private set; }

        protected override void OnConfigure(WaveFormat format) => TimesConfigured++;

        protected override void ProcessBlock(Span<float> buffer)
        {
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] += amount;
        }
    }

    private sealed class Gain : AudioEffect
    {
        private readonly float amount;

        public Gain(float amount)
        {
            this.amount = amount;
        }

        protected override void OnConfigure(WaveFormat format)
        {
        }

        protected override void ProcessBlock(Span<float> buffer)
        {
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] *= amount;
        }
    }
}
