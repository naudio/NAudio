using System;
using System.Reflection;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Wasapi;

[TestFixture]
public class WasapiRecorderInitializationTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [TestCase(AudioClientShareMode.Shared, false, 37, 0)]
    [TestCase(AudioClientShareMode.Shared, true, 37, 0)]
    [TestCase(AudioClientShareMode.Exclusive, false, 37, 0)]
    [TestCase(AudioClientShareMode.Exclusive, true, 37, 370000)]
    [TestCase(AudioClientShareMode.Exclusive, true, 127, 1270000)]
    public void StandardInitializationUsesPeriodForExclusiveEventOnly(
        AudioClientShareMode shareMode, bool eventSync, int bufferMilliseconds, long expectedPeriod)
    {
        var nativeClient = new RecordingAudioClient();
        using var recorder = CreateRecorder(nativeClient, shareMode, eventSync, bufferMilliseconds);

        InvokeInitialization(recorder, "InitializeStandard");

        var expectedFlags = shareMode == AudioClientShareMode.Shared
            ? AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality
            : AudioClientStreamFlags.None;
        if (eventSync)
            expectedFlags |= AudioClientStreamFlags.EventCallback;

        Assert.Multiple(() =>
        {
            Assert.That(nativeClient.InitializeCalls, Is.EqualTo(1));
            Assert.That(nativeClient.ShareMode, Is.EqualTo(shareMode));
            Assert.That(nativeClient.Flags, Is.EqualTo(expectedFlags));
            Assert.That(nativeClient.BufferDuration, Is.EqualTo(bufferMilliseconds * 10000L));
            Assert.That(nativeClient.Periodicity, Is.EqualTo(expectedPeriod));
            Assert.That(nativeClient.EventHandle != IntPtr.Zero, Is.EqualTo(eventSync));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LowLatencyFallbackUsesSharedStandardPeriod(bool eventSync)
    {
        var nativeClient = new RecordingAudioClient();
        using var recorder = CreateRecorder(nativeClient, AudioClientShareMode.Shared, eventSync, 37);
        typeof(WasapiRecorder).GetField("preferLowLatency", PrivateInstance).SetValue(recorder, true);

        InvokeInitialization(recorder, "InitializeAudioClientCore");

        Assert.Multiple(() =>
        {
            Assert.That(recorder.LowLatencyActive, Is.False);
            Assert.That(recorder.LowLatencyUnavailableReason, Is.Not.Null.And.Not.Empty);
            Assert.That(nativeClient.InitializeCalls, Is.EqualTo(1));
            Assert.That(nativeClient.ShareMode, Is.EqualTo(AudioClientShareMode.Shared));
            Assert.That(nativeClient.BufferDuration, Is.EqualTo(370000));
            Assert.That(nativeClient.Periodicity, Is.Zero);
            Assert.That(nativeClient.EventHandle != IntPtr.Zero, Is.EqualTo(eventSync));
        });
    }

    private static WasapiRecorder CreateRecorder(RecordingAudioClient nativeClient,
        AudioClientShareMode shareMode, bool eventSync, int bufferMilliseconds)
    {
        // Use the routing constructor to supply an in-process audio client without audio hardware.
        var constructor = typeof(WasapiRecorder).GetConstructor(PrivateInstance, null,
            new[] { typeof(AudioClient), typeof(bool), typeof(int), typeof(WaveFormat), typeof(string), typeof(bool), typeof(bool) }, null);
        var recorder = (WasapiRecorder)constructor.Invoke(new object[]
        {
            new AudioClient(nativeClient), eventSync, bufferMilliseconds, new WaveFormat(48000, 16, 2), null, true, false
        });
        typeof(WasapiRecorder).GetField("shareMode", PrivateInstance).SetValue(recorder, shareMode);
        return recorder;
    }

    private static void InvokeInitialization(WasapiRecorder recorder, string method) =>
        typeof(WasapiRecorder).GetMethod(method, PrivateInstance).Invoke(recorder, null);

    private sealed class RecordingAudioClient : IAudioClient
    {
        public int InitializeCalls { get; private set; }
        public AudioClientShareMode ShareMode { get; private set; }
        public AudioClientStreamFlags Flags { get; private set; }
        public long BufferDuration { get; private set; }
        public long Periodicity { get; private set; }
        public IntPtr EventHandle { get; private set; }

        public int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags flags,
            long bufferDuration, long periodicity, IntPtr format, in Guid sessionGuid)
        {
            InitializeCalls++;
            ShareMode = shareMode;
            Flags = flags;
            BufferDuration = bufferDuration;
            Periodicity = periodicity;
            return 0;
        }

        public int SetEventHandle(IntPtr eventHandle)
        {
            EventHandle = eventHandle;
            return 0;
        }

        public int GetBufferSize(out uint bufferSize) => throw new NotSupportedException();
        public int GetStreamLatency(out long latency) => throw new NotSupportedException();
        public int GetCurrentPadding(out int currentPadding) => throw new NotSupportedException();
        public int IsFormatSupported(AudioClientShareMode shareMode, IntPtr format, out IntPtr closestMatchFormat) => throw new NotSupportedException();
        public int GetMixFormat(out IntPtr deviceFormatPointer) => throw new NotSupportedException();
        public int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod) => throw new NotSupportedException();
        public int Start() => throw new NotSupportedException();
        public int Stop() => throw new NotSupportedException();
        public int Reset() => throw new NotSupportedException();
        public int GetService(in Guid interfaceId, out IntPtr interfacePointer) => throw new NotSupportedException();
    }
}
