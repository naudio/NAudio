using System;
using System.Threading;
using NUnit.Framework;
using NAudio.CoreAudioApi;
using NAudio.Wave;

#pragma warning disable CS0618

namespace NAudio.Windows.Tests.Wasapi;

[TestFixture]
[Category("IntegrationTest")]
[Platform("Win")]
public class WasapiOutDisposeTests
{
    private SynchronizationContext previousContext;

    [SetUp]
    public void SetUp()
    {
        // Save before Assert.Ignore can end SetUp, so TearDown always restores the right context.
        previousContext = SynchronizationContext.Current;
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var device))
        {
            Assert.Ignore("No default render endpoint available on this machine");
            return;
        }
        device.Dispose();
        SynchronizationContext.SetSynchronizationContext(null);
    }

    [TearDown]
    public void TearDown() => SynchronizationContext.SetSynchronizationContext(previousContext);

    private sealed class EmptyProvider(WaveFormat waveFormat) : IWaveProvider
    {
        public WaveFormat WaveFormat => waveFormat;

        public int Read(Span<byte> buffer) => 0;
    }

    [Test]
    public void Dispose_WaitsForPlaybackStoppedHandler()
    {
        using var player = new WasapiOut();
        using var handlerEntered = new ManualResetEventSlim(false);
        using var handlerDone = new ManualResetEventSlim(false);
        player.PlaybackStopped += (_, _) =>
        {
            handlerEntered.Set();
            Thread.Sleep(300);
            handlerDone.Set();
        };

        player.Init(new EmptyProvider(WaveFormat.CreateIeeeFloatWaveFormat(44100, 2)));
        player.Play();

        Assert.That(handlerEntered.Wait(5000), Is.True, "PlaybackStopped never fired");
        player.Dispose();
        Assert.That(handlerDone.IsSet, Is.True, "Dispose returned while the play thread was still in PlaybackStopped");
    }

    [Test]
    public void Dispose_FromPlaybackStoppedHandler_DoesNotDeadlock()
    {
        using var player = new WasapiOut();
        using var disposed = new ManualResetEventSlim(false);
        player.PlaybackStopped += (_, _) =>
        {
            player.Dispose();
            disposed.Set();
        };

        player.Init(new EmptyProvider(WaveFormat.CreateIeeeFloatWaveFormat(44100, 2)));
        player.Play();

        Assert.That(disposed.Wait(5000), Is.True, "Dispose called from PlaybackStopped did not return");
    }
}
