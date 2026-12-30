using System;
using NAudio.Effects;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudioTests.Effects;

[TestFixture]
[Category("UnitTest")]
public class SendBusTests
{
    // a trivial effect that scales its buffer, so the bus mechanics are
    // testable without depending on a particular reverb/chorus
    private sealed class GainEffect : IAudioEffect
    {
        private readonly float gain;
        public GainEffect(float gain) => this.gain = gain;
        public void Configure(WaveFormat format) { }
        public void Process(Span<float> buffer)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= gain;
        }
        public void Reset() { }
        public int LatencySamples => 0;
    }

    private static WaveFormat Stereo => WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

    [Test]
    public void ProcessReturnAddsWetSignalToDestination()
    {
        var bus = new SendBus(new GainEffect(2f));
        bus.Configure(Stereo, 4);

        var send = bus.PrepareSend(4);          // 4 frames * 2 channels = 8 samples
        for (int i = 0; i < send.Length; i++) send[i] = 1f;

        var destination = new float[8];
        for (int i = 0; i < destination.Length; i++) destination[i] = 0.5f;

        bus.ProcessReturn(destination, 4);

        // each destination sample = dry 0.5 + wet (1 * gain 2) = 2.5
        foreach (var s in destination) Assert.That(s, Is.EqualTo(2.5f).Within(1e-6f));
    }

    [Test]
    public void PrepareSendClearsTheBufferEachBlock()
    {
        var bus = new SendBus(new GainEffect(1f));
        bus.Configure(Stereo, 4);

        var first = bus.PrepareSend(4);
        for (int i = 0; i < first.Length; i++) first[i] = 1f;
        bus.ProcessReturn(new float[8], 4);

        // a fresh PrepareSend must hand back a cleared buffer, not last block's
        var second = bus.PrepareSend(4);
        foreach (var s in second) Assert.That(s, Is.EqualTo(0f));
    }

    [TestCase(0f, 0.5f)]
    [TestCase(0.25f, 1f)]
    [TestCase(2f, 4.5f)]
    [TestCase(-1f, 0.5f)] // the same as 0
    public void ReturnGainScalesOnlyTheWetSignal(float gain, float expected)
    {
        var bus = new SendBus(new GainEffect(2f)) { ReturnGain = gain };
        bus.Configure(Stereo, 4);
        Assert.That(Process(bus, 4), Is.All.EqualTo(expected).Within(1e-6f));
    }

    [Test]
    public void ChangingReturnGainWhilePlayingIsSmooth()
    {
        var bus = new SendBus(new GainEffect(2f));
        bus.Configure(Stereo, 480);
        Assert.That(Process(bus, 480), Is.All.EqualTo(2.5f));

        bus.ReturnGain = 0f;
        var last = 2.5f;
        for (var block = 0; block < 10; block++)
        {
            var output = Process(bus, 480);
            for (var i = 0; i < output.Length; i += 2)
            {
                Assert.That(output[i + 1], Is.EqualTo(output[i]), "both channels together");
                Assert.That(last - output[i], Is.InRange(0f, 0.01f));
                last = output[i];
            }
        }
        Assert.That(last, Is.EqualTo(0.5f), "only the dry signal is left");
    }

    [Test]
    public void ResetFinishesAChangeOfReturnGain()
    {
        var bus = new SendBus(new GainEffect(2f));
        bus.Configure(Stereo, 4);
        Process(bus, 4);
        bus.ReturnGain = 0f;
        bus.Reset();
        Assert.That(Process(bus, 4), Is.All.EqualTo(0.5f));
    }

    [Test]
    public void ReturnGainChangedWhileIdleAppliesAtOnce()
    {
        var bus = new SendBus(new GainEffect(2f)) { IdleTimeoutFrames = 4 };
        bus.Configure(Stereo, 4);
        bus.ReturnGain = 0f;
        bus.PrepareSend(4);
        bus.ProcessReturn(new float[8], 4, inputWritten: false);
        Assert.That(Process(bus, 4), Is.All.EqualTo(0.5f));
    }

    /// <summary>Sends a steady 1, and adds the return to a mix of 0.5.</summary>
    private static float[] Process(SendBus bus, int frames)
    {
        bus.PrepareSend(frames).Fill(1f);
        var destination = new float[frames * 2];
        Array.Fill(destination, 0.5f);
        bus.ProcessReturn(destination, frames);
        return destination;
    }
}
