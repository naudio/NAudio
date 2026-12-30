using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Wasapi;

/// <summary>
/// Checks that <see cref="WasapiRecorder"/> releases each packet before asking for the size of the next.
/// While a packet is held, GetNextPacketSize reports that same packet again, which used to cause an extra
/// zero-length DataAvailable callback each time the last available packet had been read.
/// </summary>
[TestFixture]
[Platform("Win")]
public partial class WasapiRecorderPacketTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void RaisesOneCallbackPerPacket(bool eventSync)
    {
        using var captureClient = new FakeCaptureClient(
            (480, AudioClientBufferFlags.None), (441, AudioClientBufferFlags.Silent), (160, AudioClientBufferFlags.None));
        using var recorder = CreateRecorder(captureClient, eventSync);
        var lengths = new List<int>();
        recorder.DataAvailable += (buffer, _, _, _) => lengths.Add(buffer.Length);

        var error = Record(recorder, () => captureClient.Drained.Wait(5000));

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(lengths, Is.EqualTo(new[] { 480 * 4, 441 * 4, 160 * 4 }));
            Assert.That(captureClient.IsPacketHeld, Is.False);
        });
    }

    [Test]
    public void ReleasesPacketWhenHandlerThrows()
    {
        using var captureClient = new FakeCaptureClient(
            (480, AudioClientBufferFlags.None), (480, AudioClientBufferFlags.None));
        using var recorder = CreateRecorder(captureClient, eventSync: false);
        var thrown = new InvalidOperationException("handler failure");
        recorder.DataAvailable += (_, _, _, _) => throw thrown;

        var error = Record(recorder, () => { }, stop: false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.SameAs(thrown));
            Assert.That(captureClient.ReleaseCalls, Is.EqualTo(1));
            Assert.That(captureClient.IsPacketHeld, Is.False);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisposeFromRecordingStoppedHandlerDoesNotDeadlock(bool disposeAsync)
    {
        // NUnit's context would raise RecordingStopped on another thread; without one it is raised on the capture thread.
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            using var captureClient = new FakeCaptureClient((480, AudioClientBufferFlags.None));
            var recorder = CreateRecorder(captureClient, eventSync: false);
            var disposed = new ManualResetEventSlim();
            recorder.RecordingStopped += (_, _) =>
            {
                if (disposeAsync)
                    recorder.DisposeAsync().AsTask().Wait();
                else
                    recorder.Dispose();
                disposed.Set();
            };

            recorder.StartRecording();
            recorder.StopRecording();

            Assert.That(disposed.Wait(5000), Is.True, "Dispose did not return when called from the RecordingStopped handler.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    [TestCase(AudioClientShareMode.Shared, false)]
    [TestCase(AudioClientShareMode.Shared, true)]
    [TestCase(AudioClientShareMode.Exclusive, false)]
    [TestCase(AudioClientShareMode.Exclusive, true)]
    [Category("IntegrationTest")]
    public void RealDeviceRaisesNoEmptyCallbacks(AudioClientShareMode shareMode, bool eventSync)
    {
        const int recordMilliseconds = 500;
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            Assert.Ignore("No default capture device.");
        using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);

        var builder = new WasapiRecorderBuilder().WithDevice(device).WithBufferLength(20);
        builder = eventSync ? builder.WithEventSync() : builder.WithPollingSync();
        if (shareMode == AudioClientShareMode.Exclusive)
            builder = builder.WithExclusiveMode().WithFormat(FindExclusiveFormat(device));
        using var recorder = builder.Build();

        int callbacks = 0, emptyCallbacks = 0;
        long bytes = 0;
        recorder.DataAvailable += (buffer, _, _, _) =>
        {
            callbacks++;
            bytes += buffer.Length;
            if (buffer.IsEmpty)
                emptyCallbacks++;
        };

        Exception error = null;
        try
        {
            error = Record(recorder, () => Thread.Sleep(recordMilliseconds));
        }
        catch (AudioDeviceInUseException)
        {
            Assert.Ignore("The default capture device is in use by another application.");
        }

        var capturedMilliseconds = bytes * 1000.0 / recorder.WaveFormat.AverageBytesPerSecond;
        TestContext.Out.WriteLine($"{callbacks} callbacks, {emptyCallbacks} empty, {capturedMilliseconds:F0} ms captured");
        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(emptyCallbacks, Is.Zero);
            // Generous margin: the device takes a while to start delivering.
            Assert.That(capturedMilliseconds, Is.GreaterThan(recordMilliseconds / 2));
        });
    }

    private static WaveFormat FindExclusiveFormat(MMDevice device)
    {
        using var client = device.CreateAudioClient();
        var mix = client.MixFormat;
        foreach (var bits in new[] { 16, 24, 32 })
        {
            foreach (var format in new[] { new WaveFormat(mix.SampleRate, bits, mix.Channels), new WaveFormatExtensible(mix.SampleRate, bits, mix.Channels) })
            {
                try
                {
                    if (client.IsFormatSupported(AudioClientShareMode.Exclusive, format))
                        return format;
                }
                catch (CoreAudioException)
                {
                    // e.g. exclusive mode disabled for this endpoint
                }
            }
        }
        Assert.Ignore("The default capture device supports none of the exclusive-mode formats tried.");
        return null;
    }

    /// <summary>
    /// Records while <paramref name="whileRecording"/> runs, then returns the error RecordingStopped reported.
    /// </summary>
    private static Exception Record(WasapiRecorder recorder, Action whileRecording, bool stop = true)
    {
        using var stopped = new ManualResetEventSlim();
        Exception error = null;
        recorder.RecordingStopped += (_, e) => { error = e.Exception; stopped.Set(); };
        recorder.StartRecording();
        whileRecording();
        if (stop)
            recorder.StopRecording();
        Assert.That(stopped.Wait(5000), Is.True, "The RecordingStopped event was not raised.");
        return error;
    }

    private static WasapiRecorder CreateRecorder(FakeCaptureClient captureClient, bool eventSync)
    {
        // Use the routing constructor to supply an in-process audio client without audio hardware.
        var constructor = typeof(WasapiRecorder).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(AudioClient), typeof(bool), typeof(int), typeof(WaveFormat), typeof(string), typeof(bool), typeof(bool), typeof(bool)], null);
        return (WasapiRecorder)constructor.Invoke(
            [new AudioClient(new FakeAudioClient(captureClient)), eventSync, 10, new WaveFormat(48000, 16, 2), null, true, false, false]);
    }

    private sealed class FakeAudioClient(FakeCaptureClient captureClient) : IAudioClient
    {
        public int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags flags,
            long bufferDuration, long periodicity, IntPtr format, in Guid sessionGuid) => 0;
        public int SetEventHandle(IntPtr eventHandle) => 0;
        public int Start() => 0;
        public int Stop() => 0;
        public int Reset() => 0;

        public int GetService(in Guid interfaceId, out IntPtr interfacePointer)
        {
            var unknown = ComActivation.ComWrappers.GetOrCreateComInterfaceForObject(captureClient, CreateComInterfaceFlags.None);
            try
            {
                return Marshal.QueryInterface(unknown, in interfaceId, out interfacePointer);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        public int GetBufferSize(out uint bufferSize) => throw new NotSupportedException();
        public int GetStreamLatency(out long latency) => throw new NotSupportedException();
        public int GetCurrentPadding(out int currentPadding) => throw new NotSupportedException();
        public int IsFormatSupported(AudioClientShareMode shareMode, IntPtr format, out IntPtr closestMatchFormat) => throw new NotSupportedException();
        public int GetMixFormat(out IntPtr deviceFormatPointer) => throw new NotSupportedException();
        public int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod) => throw new NotSupportedException();
    }

    /// <summary>
    /// Hands out a fixed list of packets with WASAPI's semantics: a packet stays at the head of the
    /// queue, and GetNextPacketSize keeps reporting it, until ReleaseBuffer is called.
    /// </summary>
    [GeneratedComClass]
    internal sealed partial class FakeCaptureClient : IAudioCaptureClient, IDisposable
    {
        private const int AUDCLNT_S_BUFFER_EMPTY = 0x08890001;
        private const int AUDCLNT_E_OUT_OF_ORDER = unchecked((int)0x88890007);

        private readonly Queue<(int Frames, AudioClientBufferFlags Flags)> packets;
        private readonly IntPtr data = Marshal.AllocHGlobal(4096);

        public FakeCaptureClient(params (int Frames, AudioClientBufferFlags Flags)[] packets) => this.packets = new(packets);

        /// <summary>Set once the recorder has seen that there are no more packets.</summary>
        public ManualResetEventSlim Drained { get; } = new();
        public bool IsPacketHeld { get; private set; }
        public int ReleaseCalls { get; private set; }

        public int GetBuffer(out IntPtr dataBuffer, out int numFramesToRead, out AudioClientBufferFlags bufferFlags,
            out long devicePosition, out long qpcPosition)
        {
            dataBuffer = data;
            numFramesToRead = 0;
            bufferFlags = AudioClientBufferFlags.None;
            devicePosition = qpcPosition = 0;
            if (IsPacketHeld)
                return AUDCLNT_E_OUT_OF_ORDER;
            if (packets.Count == 0)
                return AUDCLNT_S_BUFFER_EMPTY;
            (numFramesToRead, bufferFlags) = packets.Peek();
            IsPacketHeld = true;
            return 0;
        }

        public int ReleaseBuffer(int numFramesRead)
        {
            ReleaseCalls++;
            if (numFramesRead == 0)
                return 0;
            if (!IsPacketHeld)
                return AUDCLNT_E_OUT_OF_ORDER;
            packets.Dequeue();
            IsPacketHeld = false;
            return 0;
        }

        public int GetNextPacketSize(out int numFramesInNextPacket)
        {
            numFramesInNextPacket = packets.Count == 0 ? 0 : packets.Peek().Frames;
            if (packets.Count == 0)
                Drained.Set();
            return 0;
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(data);
            Drained.Dispose();
        }
    }
}
