using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Wasapi;

/// <summary>
/// Tests the Initialize rules shared by WasapiRecorder and WasapiCapture against a fake IAudioClient,
/// so the aligned-buffer retry is covered without a device that needs it.
/// </summary>
[TestFixture]
public class AudioClientInitializerTests
{
    private const AudioClientStreamFlags EventFlags = AudioClientStreamFlags.EventCallback;
    private const long RequestedDuration = 230000;
    private const uint AlignedFrames = 1088;
    private const long AlignedDuration = 226667; // 1088 frames at 48kHz, rounded to the nearest 100ns

    private static readonly WaveFormat Format = new(48000, 16, 2);

    [TestCase(AudioClientShareMode.Shared, AudioClientStreamFlags.AutoConvertPcm, 0)]
    [TestCase(AudioClientShareMode.Shared, AudioClientStreamFlags.AutoConvertPcm | EventFlags, 0)]
    [TestCase(AudioClientShareMode.Exclusive, AudioClientStreamFlags.None, 0)]
    [TestCase(AudioClientShareMode.Exclusive, EventFlags, RequestedDuration)]
    public void PeriodicityIsOnlySetForExclusiveEventMode(AudioClientShareMode shareMode,
        AudioClientStreamFlags flags, long expectedPeriodicity)
    {
        var fake = new FakeAudioClient();
        var original = new AudioClient(fake);
        var client = original;

        var duration = AudioClientInitializer.Initialize(ref client, shareMode, flags, RequestedDuration, Format,
            UnexpectedCreate);

        Assert.That(duration, Is.EqualTo(RequestedDuration));
        Assert.That(client, Is.SameAs(original));
        Assert.That(fake.InitializeCalls, Is.EqualTo(new[]
        {
            new InitializeCall(shareMode, flags, RequestedDuration, expectedPeriodicity)
        }));
    }

    [Test]
    public void NotAlignedIsRetriedOnNewClientWithAlignedDuration()
    {
        var original = new AudioClient(new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned));
        var originalDisposedBeforeRetry = false;
        var replacementFake = new FakeAudioClient { OnInitialize = () => originalDisposedBeforeRetry = IsDisposed(original) };
        var replacement = new AudioClient(replacementFake);
        var client = original;

        var duration = InitializeExclusiveEvent(ref client, () => replacement);

        Assert.That(duration, Is.EqualTo(AlignedDuration));
        Assert.That(client, Is.SameAs(replacement));
        Assert.That(originalDisposedBeforeRetry, Is.True, "The old client must be released before the new one is initialized");
        Assert.That(replacementFake.InitializeCalls, Is.EqualTo(new[]
        {
            new InitializeCall(AudioClientShareMode.Exclusive, EventFlags, AlignedDuration, AlignedDuration)
        }));
    }

    [Test]
    public void ClientPropertiesAreReappliedBeforeRetry()
    {
        var original = new AudioClient(new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned));
        AudioClientStreamOptions? optionsAtInitialize = null;
        var replacementFake = new FakeAudioClient();
        replacementFake.OnInitialize = () => optionsAtInitialize = replacementFake.Options;
        var client = original;

        InitializeExclusiveEvent(ref client, () => new AudioClient(replacementFake),
            c => c.SetClientProperties(AudioStreamCategory.Other, AudioClientStreamOptions.Raw));

        Assert.That(optionsAtInitialize, Is.EqualTo(AudioClientStreamOptions.Raw));
    }

    [Test]
    public void SessionIsUsedForBothTheFirstAttemptAndTheRetry()
    {
        var session = Guid.NewGuid();
        var originalFake = new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned);
        var replacementFake = new FakeAudioClient();
        var client = new AudioClient(originalFake);
        const AudioClientStreamFlags flags = EventFlags | AudioClientStreamFlags.SessionDisplayHide;

        AudioClientInitializer.Initialize(ref client, AudioClientShareMode.Exclusive, flags, RequestedDuration,
            Format, () => new AudioClient(replacementFake), sessionGuid: session);

        Assert.That(originalFake.SessionGuids, Is.EqualTo(new[] { session }));
        Assert.That(replacementFake.SessionGuids, Is.EqualTo(new[] { session }));
        Assert.That(replacementFake.InitializeCalls[0].Flags, Is.EqualTo(flags));
    }

    [TestCase(AudioClientErrorCode.DeviceInUse)]
    [TestCase(AudioClientErrorCode.UnsupportedFormat)]
    [TestCase(AudioClientErrorCode.BufferDurationPeriodNotEqual)]
    public void OtherErrorsAreNotRetried(int hresult)
    {
        var original = new AudioClient(new FakeAudioClient(hresult));
        var client = original;

        var ex = Assert.Catch<COMException>(() => InitializeExclusiveEvent(ref client, UnexpectedCreate));

        Assert.That(ex.ErrorCode, Is.EqualTo(hresult));
        Assert.That(client, Is.SameAs(original));
        Assert.That(IsDisposed(original), Is.False);
    }

    [TestCase(AudioClientShareMode.Shared, EventFlags)]
    [TestCase(AudioClientShareMode.Exclusive, AudioClientStreamFlags.None)]
    public void NotAlignedIsOnlyRetriedInExclusiveEventMode(AudioClientShareMode shareMode, AudioClientStreamFlags flags)
    {
        var client = new AudioClient(new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned));

        var ex = Assert.Catch<COMException>(() => AudioClientInitializer.Initialize(ref client, shareMode, flags,
            RequestedDuration, Format, UnexpectedCreate));

        Assert.That(ex.ErrorCode, Is.EqualTo(AudioClientErrorCode.BufferSizeNotAligned));
    }

    [TestCase(AudioClientErrorCode.DeviceInUse)]
    [TestCase(AudioClientErrorCode.BufferSizeNotAligned)]
    public void FailedRetrySurfacesItsErrorAndLeavesCallerWithTheNewClient(int hresult)
    {
        var original = new AudioClient(new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned));
        var replacement = new AudioClient(new FakeAudioClient(hresult));
        var client = original;
        var created = 0;

        var ex = Assert.Catch<COMException>(() => InitializeExclusiveEvent(ref client, () =>
        {
            created++;
            return replacement;
        }));

        Assert.That(ex.ErrorCode, Is.EqualTo(hresult));
        Assert.That(created, Is.EqualTo(1), "Only one retry should be attempted");
        Assert.That(client, Is.SameAs(replacement));
        Assert.That(IsDisposed(replacement), Is.False);
        Assert.That(IsDisposed(original), Is.True);
    }

    [Test]
    public void FailedRecreationSurfacesItsErrorAndLeavesCallerWithTheOldClient()
    {
        var original = new AudioClient(new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned));
        var client = original;

        Assert.Throws<AudioDeviceDisconnectedException>(() => InitializeExclusiveEvent(ref client,
            () => throw new AudioDeviceDisconnectedException(AudioClientErrorCode.DeviceInvalidated)));

        Assert.That(client, Is.SameAs(original));
        Assert.That(IsDisposed(original), Is.False);
    }

    [Test]
    public void FailureToReapplyPropertiesLeavesCallerWithTheNewClient()
    {
        var original = new AudioClient(new FakeAudioClient(AudioClientErrorCode.BufferSizeNotAligned));
        var replacementFake = new FakeAudioClient();
        var replacement = new AudioClient(replacementFake);
        var client = original;

        Assert.Throws<InvalidOperationException>(() => InitializeExclusiveEvent(ref client, () => replacement,
            _ => throw new InvalidOperationException()));

        Assert.That(client, Is.SameAs(replacement));
        Assert.That(replacementFake.InitializeCalls, Is.Empty);
        Assert.That(IsDisposed(replacement), Is.False);
    }

    /// <summary>
    /// Runs the retry against real hardware. Render endpoints are included because many capture drivers never
    /// ask for an aligned buffer; the stream is initialized but never started, so nothing is played.
    /// </summary>
    [Test]
    [Category("IntegrationTest")]
    public void RetrySucceedsOnRealEndpointThatNeedsAlignedBuffer()
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
        {
            using var probe = device.CreateAudioClient();
            var format = new[] { 48000, 44100 }.SelectMany(rate => new[] { 2, 1 }.Select(ch => new WaveFormat(rate, 16, ch)))
                .FirstOrDefault(f => IsSupportedExclusively(probe, f));
            if (format == null)
                continue;

            var original = device.CreateAudioClient();
            var client = original;
            try
            {
                const long requested = 101587;
                var duration = AudioClientInitializer.Initialize(ref client, AudioClientShareMode.Exclusive, EventFlags,
                    requested, format, device.CreateAudioClient);
                if (ReferenceEquals(client, original))
                    continue; // this endpoint accepted the unaligned size

                TestContext.Out.WriteLine($"{device.FriendlyName}: {format}, {requested} -> {duration}");
                Assert.That(IsDisposed(original), Is.True);
                Assert.That(client.BufferSize, Is.EqualTo(Math.Round(duration * (double)format.SampleRate / 10000000)));
                return;
            }
            catch (AudioDeviceInUseException)
            {
                // another application has this endpoint; try the next
            }
            finally
            {
                client.Dispose();
            }
        }
        Assert.Ignore("No active endpoint returned AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED.");
    }

    private static bool IsSupportedExclusively(AudioClient client, WaveFormat format)
    {
        try
        {
            return client.IsFormatSupported(AudioClientShareMode.Exclusive, format);
        }
        catch (CoreAudioException)
        {
            return false; // e.g. exclusive mode disabled for this endpoint
        }
    }

    private static long InitializeExclusiveEvent(ref AudioClient client, Func<AudioClient> createClient,
        Action<AudioClient> applyClientProperties = null) =>
        AudioClientInitializer.Initialize(ref client, AudioClientShareMode.Exclusive, EventFlags, RequestedDuration,
            Format, createClient, applyClientProperties);

    private static AudioClient UnexpectedCreate() => throw new AssertionException("No replacement client should be created");

    private static bool IsDisposed(AudioClient client)
    {
        try
        {
            _ = client.BufferSize;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private record struct InitializeCall(AudioClientShareMode ShareMode, AudioClientStreamFlags Flags,
        long BufferDuration, long Periodicity);

    private sealed class FakeAudioClient(int initializeResult = 0) : IAudioClient, IAudioClient2
    {
        public List<InitializeCall> InitializeCalls { get; } = new();
        public List<Guid> SessionGuids { get; } = new();
        public Action OnInitialize { get; set; }
        public AudioClientStreamOptions? Options { get; private set; }

        public int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags streamFlags,
            long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, in Guid audioSessionGuid)
        {
            InitializeCalls.Add(new InitializeCall(shareMode, streamFlags, hnsBufferDuration, hnsPeriodicity));
            SessionGuids.Add(audioSessionGuid);
            OnInitialize?.Invoke();
            return initializeResult;
        }

        public int GetBufferSize(out uint bufferSize)
        {
            bufferSize = AlignedFrames;
            return 0;
        }

        public int SetClientProperties(IntPtr pProperties)
        {
            Options = Marshal.PtrToStructure<AudioClientProperties>(pProperties).Options;
            return 0;
        }

        public int SetEventHandle(IntPtr eventHandle) => throw new NotSupportedException();
        public int GetStreamLatency(out long latency) => throw new NotSupportedException();
        public int GetCurrentPadding(out int currentPadding) => throw new NotSupportedException();
        public int IsFormatSupported(AudioClientShareMode shareMode, IntPtr pFormat, out IntPtr closestMatchFormat) => throw new NotSupportedException();
        public int GetMixFormat(out IntPtr deviceFormatPointer) => throw new NotSupportedException();
        public int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod) => throw new NotSupportedException();
        public int Start() => throw new NotSupportedException();
        public int Stop() => throw new NotSupportedException();
        public int Reset() => throw new NotSupportedException();
        public int GetService(in Guid interfaceId, out IntPtr interfacePointer) => throw new NotSupportedException();
        public int IsOffloadCapable(AudioStreamCategory category, out int pbOffloadCapable) => throw new NotSupportedException();
        public int GetBufferSizeLimits(IntPtr pFormat, bool bEventDriven, out long phnsMinBufferDuration, out long phnsMaxBufferDuration) => throw new NotSupportedException();
    }
}
