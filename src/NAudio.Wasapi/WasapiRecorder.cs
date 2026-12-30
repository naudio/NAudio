using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace NAudio.Wave;

/// <summary>
/// Modern WASAPI audio recorder with zero-copy buffer access, MMCSS thread priority,
/// process-specific loopback capture, and IAsyncEnumerable support.
/// Created via <see cref="WasapiRecorderBuilder"/>.
/// </summary>
public class WasapiRecorder : IDisposable, IAsyncDisposable, IWaveLatency
{
    private const long ReftimesPerMillisec = 10000;

    private readonly AudioClientShareMode shareMode;
    private readonly bool isUsingEventSync;
    private readonly bool useLoopback;
    private readonly bool isProcessLoopback;
    private readonly int bufferMilliseconds;
    private readonly string? mmcssTaskName;
    private readonly bool configureEchoCancellationReference;
    private readonly string? echoCancellationReferenceEndpointId;
    private readonly bool useCommunicationsMode;
    private readonly bool useRawMode;
    private readonly bool preferLowLatency;
    private readonly bool requireLowLatency;

    // Windows only honours the hide flag on the stream that creates a session, and hides the whole session.
    // A hidden recorder therefore gets a session of its own: in the process's default session (Guid.Empty) the
    // flag would be ignored if the app were already playing audio, or would hide the app's playback as well.
    private readonly AudioClientStreamFlags sessionFlags;
    private readonly Guid sessionGuid;

    private readonly MMDevice? mmDevice;
    private readonly string? deviceId;
    private readonly string? deviceFriendlyName;
    private readonly SynchronizationContext? syncContext;

    private AudioClient? audioClient;

    private AudioClient Client => audioClient ?? throw new ObjectDisposedException(nameof(WasapiRecorder));
    private int bytesPerFrame;
    private readonly WaveFormat waveFormat;
    private bool audioClientInitialized;
    private volatile CaptureState captureState;
    private Thread? captureThread;
    private EventWaitHandle? frameEvent;
    private byte[] silenceBuffer = Array.Empty<byte>();

    /// <summary>
    /// Fired when captured audio data is available. The buffer span is only valid
    /// for the duration of the callback — copy it if you need to keep it. The handler
    /// also receives the packet's WASAPI device and QPC positions for timestamping.
    /// </summary>
    public event CaptureDataAvailableHandler? DataAvailable;

    /// <summary>
    /// Fired when recording stops, either by request or due to an error.
    /// </summary>
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    /// <summary>
    /// The capture format.
    /// </summary>
    public WaveFormat WaveFormat => waveFormat;

    /// <summary>
    /// Current capture state.
    /// </summary>
    public CaptureState CaptureState => captureState;

    /// <summary>
    /// Whether IAudioClient3 low-latency shared mode is actually in use after recording has been
    /// initialized. This is only ever true when <see cref="WasapiRecorderBuilder.WithLowLatency"/> was
    /// requested <em>and</em> the device, share mode, and capture format allowed it. When low latency
    /// was requested but could not be honoured, capture silently falls back to standard shared mode and
    /// this remains false — check it to find out what you actually got.
    /// </summary>
    public bool LowLatencyActive { get; private set; }

    /// <summary>
    /// When low latency was requested via <see cref="WasapiRecorderBuilder.WithLowLatency"/> but could
    /// not be honoured, a short human-readable explanation of why (e.g. the requested capture format did
    /// not match the device mix format). Null when low latency is active or was never requested.
    /// </summary>
    public string? LowLatencyUnavailableReason { get; private set; }

    /// <summary>
    /// The effective latency in milliseconds in use after recording has been initialized. In standard
    /// mode this is the configured buffer length, adjusted if an exclusive-mode device required an
    /// aligned buffer size; in IAudioClient3 low-latency mode it is derived from
    /// the engine period the device granted, so it is typically much smaller. Zero before
    /// <see cref="StartRecording"/> (or <see cref="CaptureAsync"/>) has initialized the audio client.
    /// </summary>
    public int LatencyMilliseconds { get; private set; }

    /// <summary>
    /// The endpoint ID of the device this recorder was created on, captured at construction — the same
    /// string accepted by <see cref="MMDeviceEnumerator.GetDevice"/>. Persist it to reopen the same
    /// physical device later (for example after the endpoint is disabled and re-enabled).
    /// </summary>
    /// <remarks>
    /// Null when there is no fixed capture endpoint — that is, process-loopback capture
    /// (<see cref="WasapiRecorderBuilder.WithProcessLoopback"/>) or when following the default device
    /// with automatic stream routing (<see cref="WasapiRecorderBuilder.WithDefaultDeviceStreamRouting"/>),
    /// where Windows may transparently reroute the stream at any time. To discover the current default
    /// endpoint in the routing case, resolve it yourself via
    /// <see cref="MMDeviceEnumerator.GetDefaultAudioEndpoint"/> and track changes with an
    /// <see cref="NAudio.CoreAudioApi.MMDeviceNotificationClient"/>.
    /// </remarks>
    public string? DeviceId => deviceId;

    /// <summary>
    /// The friendly name of the device this recorder was created on (e.g. "Microphone (USB Audio
    /// Device)"), captured at construction. Useful for display and logging. Null when there is no
    /// fixed capture endpoint — see <see cref="DeviceId"/>.
    /// </summary>
    public string? DeviceFriendlyName => deviceFriendlyName;

    /// <inheritdoc/>
    /// <remarks>
    /// Uses <see cref="LatencyMilliseconds"/> once the audio client has been initialised (so it
    /// reflects the actual engine period — including any reduction from IAudioClient3 low-latency
    /// mode), falling back to the requested buffer length before then.
    /// </remarks>
    public TimeSpan AverageLatency =>
        TimeSpan.FromMilliseconds(LatencyMilliseconds > 0 ? LatencyMilliseconds : bufferMilliseconds);

    /// <inheritdoc/>
    /// <remarks>
    /// Derived from <c>IAudioClient::GetCurrentPadding</c>: on a capture stream this is the
    /// count of frames already captured but not yet read by the host. Falls back to
    /// <see cref="AverageLatency"/> when not recording or before the audio client is up.
    /// </remarks>
    public TimeSpan CurrentLatency
    {
        get
        {
            if (captureState != CaptureState.Capturing || audioClient == null)
                return AverageLatency;
            try
            {
                int padding = Client.CurrentPadding;
                return TimeSpan.FromSeconds(padding / (double)waveFormat.SampleRate);
            }
            catch (COMException)
            {
                // Racing with Stop / device removal; fall back to the steady-state estimate.
                return AverageLatency;
            }
        }
    }

    internal WasapiRecorder(MMDevice device, AudioClientShareMode shareMode, bool useEventSync,
        int bufferMilliseconds, WaveFormat? requestedFormat, string? mmcssTaskName, bool useLoopback = false,
        bool configureEchoCancellationReference = false, string? echoCancellationReferenceEndpointId = null,
        bool useCommunicationsMode = false, bool preferLowLatency = false, bool requireLowLatency = false,
        bool useRawMode = false, bool hideFromVolumeMixer = false)
    {
        syncContext = SynchronizationContext.Current;
        this.shareMode = shareMode;
        isUsingEventSync = useEventSync;
        this.useLoopback = useLoopback;
        this.bufferMilliseconds = bufferMilliseconds;
        this.mmcssTaskName = mmcssTaskName;
        this.configureEchoCancellationReference = configureEchoCancellationReference;
        this.echoCancellationReferenceEndpointId = echoCancellationReferenceEndpointId;
        this.useCommunicationsMode = useCommunicationsMode;
        this.useRawMode = useRawMode;
        this.preferLowLatency = preferLowLatency;
        this.requireLowLatency = requireLowLatency;
        (sessionFlags, sessionGuid) = GetSession(hideFromVolumeMixer);

        audioClientInitialized = false;

        mmDevice = device;
        deviceId = device.ID;
        deviceFriendlyName = device.FriendlyName;
        audioClient = device.CreateAudioClient();
        waveFormat = requestedFormat ?? Client.MixFormat;
    }

    // Private constructor for process loopback (audioClient created externally via ActivateAudioInterfaceAsync)
    private WasapiRecorder(AudioClient audioClient, bool useEventSync,
        int bufferMilliseconds, WaveFormat? requestedFormat, string? mmcssTaskName)
    {
        syncContext = SynchronizationContext.Current;
        shareMode = AudioClientShareMode.Shared;
        audioClientInitialized = false;
        // The process-loopback virtual device is always event-driven (LOOPBACK | EVENTCALLBACK).
        isUsingEventSync = true;
        isProcessLoopback = true;
        this.bufferMilliseconds = bufferMilliseconds;
        this.mmcssTaskName = mmcssTaskName;
        this.audioClient = audioClient;
        // GetMixFormat is not supported on the process-loopback virtual device, so a format must
        // be supplied. Default to 44.1kHz stereo IEEE float (widely compatible).
        waveFormat = requestedFormat ?? WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    internal static async Task<WasapiRecorder> CreateProcessLoopbackAsync(uint processId, ProcessLoopbackMode mode,
        bool useEventSync, int bufferMilliseconds, WaveFormat? requestedFormat, string? mmcssTaskName)
    {
        // Process loopback uses ActivateAudioInterfaceAsync with AUDIOCLIENT_ACTIVATION_PARAMS —
        // an inherently asynchronous activation, hence the async factory.
        var audioClient = await AudioClient.ActivateProcessLoopbackAsync(processId, mode).ConfigureAwait(false);
        return new WasapiRecorder(audioClient, useEventSync, bufferMilliseconds, requestedFormat, mmcssTaskName);
    }

    // Private constructor for automatic stream routing. The audio client is activated externally via
    // ActivateAudioInterfaceAsync against the default-capture virtual endpoint, so there is no MMDevice.
    // Unlike the process-loopback device, the routing endpoint behaves like a normal shared-mode capture
    // client (GetMixFormat and AutoConvertPcm work), so this uses the standard shared path — not the
    // loopback flag. Low latency is rejected by the builder, keeping CreateAudioClient() recovery out.
    private WasapiRecorder(AudioClient audioClient, bool useEventSync, int bufferMilliseconds,
        WaveFormat? requestedFormat, string? mmcssTaskName, bool isDefaultDeviceRouting, bool useRawMode,
        bool hideFromVolumeMixer)
    {
        syncContext = SynchronizationContext.Current;
        shareMode = AudioClientShareMode.Shared;

        audioClientInitialized = false;

        isUsingEventSync = useEventSync;
        this.bufferMilliseconds = bufferMilliseconds;
        this.mmcssTaskName = mmcssTaskName;
        this.audioClient = audioClient;
        this.useRawMode = useRawMode;
        (sessionFlags, sessionGuid) = GetSession(hideFromVolumeMixer);
        waveFormat = requestedFormat ?? Client.MixFormat;
    }

    internal static async Task<WasapiRecorder> CreateDefaultDeviceRoutingAsync(
        bool useEventSync, int bufferMilliseconds, WaveFormat? requestedFormat, string? mmcssTaskName, bool useRawMode,
        bool hideFromVolumeMixer)
    {
        // Automatic stream routing follows the default capture device, re-routing transparently when
        // the default changes. Activation is asynchronous, hence the async factory.
        var audioClient = await AudioClient.ActivateDefaultDeviceAsync(DataFlow.Capture).ConfigureAwait(false);
        return new WasapiRecorder(audioClient, useEventSync, bufferMilliseconds, requestedFormat, mmcssTaskName,
            isDefaultDeviceRouting: true, useRawMode: useRawMode, hideFromVolumeMixer: hideFromVolumeMixer);
    }

    private static (AudioClientStreamFlags Flags, Guid Guid) GetSession(bool hideFromVolumeMixer) =>
        hideFromVolumeMixer
            ? (AudioClientStreamFlags.SessionDisplayHide, Guid.NewGuid())
            : (AudioClientStreamFlags.None, Guid.Empty);

    /// <summary>
    /// Start recording.
    /// </summary>
    public void StartRecording()
    {
        if (captureState != CaptureState.Stopped)
            throw new InvalidOperationException("Already recording");

        captureState = CaptureState.Starting;

        try
        {
            InitializeAudioClient();
            captureThread = new Thread(CaptureThread) { IsBackground = true, Name = "NAudio WasapiRecorder Capture" };
            captureThread.Start();
        }
        catch
        {
            // Any exception thrown by the try block would surface the exception back to StartRecording,
            // but it left the recorder into the invalid now Starting state.
            // The below assignment fixes that.
            captureState = CaptureState.Stopped;
            throw;
        }
    }

    /// <summary>
    /// Stop recording.
    /// </summary>
    public void StopRecording()
    {
        if (captureState != CaptureState.Stopped)
            captureState = CaptureState.Stopping;
    }

    /// <summary>
    /// Capture audio as an async enumerable. Each yielded <see cref="AudioBuffer"/> contains
    /// a copy of the captured data (safe to store/process asynchronously).
    /// Use the <see cref="DataAvailable"/> event for zero-copy processing instead.
    /// </summary>
    public async IAsyncEnumerable<AudioBuffer> CaptureAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (captureState != CaptureState.Stopped)
            throw new InvalidOperationException("Already recording");

        captureState = CaptureState.Starting;

        IntPtr mmcssHandle = IntPtr.Zero;
        try
        {
            // IMPORTANT: InitializeAudioClient must be inside the try block so that the
            // captureState field is not left in the Starting state if this throws.
            InitializeAudioClient();

            if (mmcssTaskName != null)
            {
                uint taskIndex = 0;
                mmcssHandle = NativeMethods.AvSetMmThreadCharacteristics(mmcssTaskName, ref taskIndex);
            }

            bytesPerFrame = waveFormat.BlockAlign;
            var capture = Client.AudioCaptureClient;

            Client.Start();

            // Avoid race condition where we stop immediately after starting
            if (captureState == CaptureState.Starting)
            {
                captureState = CaptureState.Capturing;
            }

            while (!cancellationToken.IsCancellationRequested && captureState == CaptureState.Capturing)
            {
                // Wait for data
                if (isUsingEventSync && frameEvent != null)
                {
                    await Task.Run(() => frameEvent.WaitOne(3 * bufferMilliseconds), cancellationToken);
                }
                else
                {
                    await Task.Delay(bufferMilliseconds / 2, cancellationToken);
                }

                // Read all available packets using IntPtr API (ref struct can't cross yield)
                int packetSize = capture.GetNextPacketSize();
                while (packetSize > 0)
                {
                    var bufferPtr = capture.GetBuffer(out var framesRead, out var flags,
                        out var devicePosition, out var qpcPosition);
                    try
                    {
                        if ((flags & AudioClientBufferFlags.Silent) == 0 && framesRead > 0)
                        {
                            int byteCount = framesRead * bytesPerFrame;
                            var data = new byte[byteCount];
                            Marshal.Copy(bufferPtr, data, 0, byteCount);
                            yield return new AudioBuffer(data, flags, devicePosition, qpcPosition);
                        }
                    }
                    finally
                    {
                        capture.ReleaseBuffer(framesRead);
                    }

                    packetSize = capture.GetNextPacketSize();
                }
            }
        }
        finally
        {
            // See SafeStopAndReset: the device may have gone away mid-capture, so cleanup must not
            // throw and mask the real exception flowing out of the iterator to the caller.
            SafeStopAndReset();
            captureState = CaptureState.Stopped;
            if (mmcssHandle != IntPtr.Zero)
                NativeMethods.AvRevertMmThreadCharacteristics(mmcssHandle);
        }
    }

    private void InitializeAudioClient()
    {
        // If the recorder has already been initialized before, it should not be initialized again.
        // Fixes #1479.
        if (audioClientInitialized) { return; }

        try
        {
            InitializeAudioClientCore();
        }
        catch
        {
            ResetAfterFailedInitialize();
            throw;
        }

        // The recorder has now been successfully initialized.
        audioClientInitialized = true;
    }

    private void InitializeAudioClientCore()
    {
        LatencyMilliseconds = bufferMilliseconds;

        // Try the IAudioClient3 low-latency shared path first when requested. It uses a much smaller
        // engine period than the configured buffer length, at the cost of higher wake-up frequency.
        if (preferLowLatency)
        {
            var precondition = LowLatencyPreconditionReason();
            if (precondition == null && TryInitializeLowLatency())
            {
                LowLatencyActive = true;
            }
            else
            {
                if (precondition != null)
                    LowLatencyUnavailableReason = precondition;
                if (requireLowLatency)
                    throw new InvalidOperationException(
                        $"Low latency was required but could not be honoured: {LowLatencyUnavailableReason}. " +
                        "Low-latency capture needs shared mode, event-driven sync, no loopback, IAudioClient3 " +
                        "support, and a capture format matching the device mix format (omit WithFormat). " +
                        "Request WithLowLatency() without required to fall back to standard shared mode instead.");
                InitializeStandard();
            }
        }
        else
        {
            InitializeStandard();
        }

        if (configureEchoCancellationReference)
        {
            // GetService for the AEC control is only valid once the stream is initialized.
            var aecControl = Client.TryGetAcousticEchoCancellationControl();
            if (aecControl == null)
            {
                throw new NotSupportedException(
                    "The capture endpoint does not support controlling the acoustic echo cancellation " +
                    "reference endpoint. This requires Windows 11 build 22621 or later and a capture " +
                    "endpoint whose AEC effect supports loopback reference control.");
            }
            // A null endpoint id lets Windows pick the loopback reference device itself.
            aecControl.SetReferenceEndpoint(echoCancellationReferenceEndpointId);
        }
    }

    /// <summary>
    /// Initialization can fail after IAudioClient::Initialize has already succeeded (e.g. no AEC
    /// reference control, or SetEventHandle failing). The client cannot be initialized twice, so swap in
    /// a fresh one, letting a later start retry from scratch and report the original error again rather
    /// than AUDCLNT_E_ALREADY_INITIALIZED.
    /// </summary>
    private void ResetAfterFailedInitialize()
    {
        LowLatencyActive = false;
        frameEvent?.Dispose();
        frameEvent = null;

        // Process-loopback and default-device-routing clients are activated asynchronously and have no
        // MMDevice to recreate from; for those a retry can still fail if Initialize had succeeded. Skip
        // a disposed recorder (audioClient null) so it stays disposed.
        if (mmDevice == null || audioClient == null)
            return;
        try
        {
            var freshClient = RecreateAudioClient();
            audioClient.Dispose();
            audioClient = freshClient;
        }
        catch
        {
            // The device may have gone away; keep the existing client so the original exception surfaces.
        }
    }

    /// <summary>
    /// Standard (non-low-latency) initialization. The audio engine handles any format conversion in
    /// shared mode via AutoConvertPcm, so the configured buffer length is honoured as requested.
    /// </summary>
    private void InitializeStandard()
    {
        long bufferDuration = bufferMilliseconds * ReftimesPerMillisec;

        AudioClientStreamFlags flags;
        if (isProcessLoopback)
        {
            // The process-loopback virtual device only accepts LOOPBACK (+ EVENTCALLBACK below)
            // with an explicit PCM format; AutoConvertPcm/SrcDefaultQuality and the session flags are
            // not supported. It has no session in the volume mixer, so there is nothing to hide.
            flags = AudioClientStreamFlags.Loopback;
        }
        else
        {
            flags = shareMode == AudioClientShareMode.Shared
                ? AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality
                : AudioClientStreamFlags.None;

            if (useLoopback)
                flags |= AudioClientStreamFlags.Loopback;
            flags |= sessionFlags;
        }

        if (isUsingEventSync)
            flags |= AudioClientStreamFlags.EventCallback;

        // The communications signal-processing mode must be requested before Initialize. It is what
        // engages the system's AEC/NS/AGC capture pipeline (and exposes the AEC reference control) on
        // most endpoints. Raw mode is the opposite — it bypasses that processing — so the builder rejects
        // combining the two. Process-loopback clients have no IAudioClient2 and are excluded by the builder.
        ApplyClientProperties(Client);

        if (shareMode == AudioClientShareMode.Exclusive)
            ThrowIfFormatNotSupportedInExclusiveMode();

        long actualDuration = AudioClientInitializer.Initialize(ref audioClient, shareMode, flags, bufferDuration,
            waveFormat, RecreateAudioClient, ApplyClientProperties, sessionGuid);
        LatencyMilliseconds = (int)Math.Round(actualDuration / (double)ReftimesPerMillisec);

        if (isUsingEventSync)
        {
            frameEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
            Client.SetEventHandle(frameEvent.SafeWaitHandle.DangerousGetHandle());
        }
    }

    private void ApplyClientProperties(AudioClient client)
    {
        if (useCommunicationsMode)
            client.SetClientProperties(AudioStreamCategory.Communications);
        else if (useRawMode)
            client.SetClientProperties(AudioStreamCategory.Other, AudioClientStreamOptions.Raw);
    }

    /// <summary>
    /// Exclusive mode does no format conversion, and many devices do not accept their shared-mode mix format
    /// (the default when no format was requested), so explain the problem rather than let Initialize fail.
    /// </summary>
    private void ThrowIfFormatNotSupportedInExclusiveMode()
    {
        if (Client.IsFormatSupported(AudioClientShareMode.Exclusive, waveFormat))
            return;
        throw new AudioFormatNotSupportedException(
            $"The device does not support the capture format ({waveFormat}) in exclusive mode. Use WithFormat to " +
            "request a format it does support (AudioClient.IsFormatSupported can check one), or use shared mode. " +
            "Without WithFormat the shared-mode mix format is used, which many devices do not accept in exclusive mode.",
            AudioClientErrorCode.UnsupportedFormat)
        { RequestedFormat = waveFormat };
    }

    /// <summary>
    /// Returns a human-readable reason why IAudioClient3 low-latency capture cannot be attempted for the
    /// current configuration, or null if all preconditions are satisfied. IAudioClient3's
    /// InitializeSharedAudioStream only supports a shared, event-driven stream in the device mix format —
    /// it does no format conversion and the loopback flag is not permitted.
    /// </summary>
    private string? LowLatencyPreconditionReason()
    {
        if (isProcessLoopback)
            return "process-loopback capture cannot use IAudioClient3 low-latency mode";
        if (useLoopback)
            return "loopback capture cannot use IAudioClient3 low-latency mode (the loopback stream flag is incompatible with a shared low-latency stream)";
        if (shareMode != AudioClientShareMode.Shared)
            return "low latency is only available in shared mode";
        if (!isUsingEventSync)
            return "low latency requires event-driven synchronization; use WithEventSync()";
        if (!Client.SupportsAudioClient3)
            return "IAudioClient3 is not supported on this device (requires Windows 10 version 1607 or later)";
        if (!waveFormat.Equals(Client.MixFormat))
            return $"the requested capture format ({waveFormat}) does not match the device mix format ({Client.MixFormat}); " +
                   "low-latency shared capture cannot convert formats — omit WithFormat to capture at the device mix format";
        return null;
    }

    /// <summary>
    /// Performs the IAudioClient3 low-latency COM initialization against the device mix format (which
    /// <see cref="LowLatencyPreconditionReason"/> has already confirmed matches <see cref="waveFormat"/>).
    /// Returns false — leaving a fresh <see cref="audioClient"/> ready for the standard path and
    /// recording <see cref="LowLatencyUnavailableReason"/> — if the engine declines.
    /// </summary>
    private bool TryInitializeLowLatency()
    {
        AudioClientPeriodInfo periodInfo;
        try
        {
            periodInfo = Client.GetSharedModeEnginePeriod(waveFormat);
        }
        catch (COMException)
        {
            LowLatencyUnavailableReason = "the audio engine did not report a low-latency period for this format";
            return false;
        }

        var periodInFrames = periodInfo.ChooseLowestLatencyPeriod();

        // The communications signal-processing mode (if requested) must be set before initialization;
        // it is independent of the low-latency periodicity. Raw mode is mutually exclusive with it.
        ApplyClientProperties(Client);

        try
        {
            // EventCallback is the only stream flag InitializeSharedAudioStream supports; session flags are allowed.
            Client.InitializeSharedAudioStream(
                AudioClientStreamFlags.EventCallback | sessionFlags, periodInFrames, waveFormat, sessionGuid);
        }
        catch (COMException)
        {
            // The engine declined this period/format combination. The client may be in a partially
            // initialized state, so recreate it before the standard path runs.
            Client.Dispose();
            audioClient = RecreateAudioClient();
            LowLatencyUnavailableReason = "the audio engine declined the low-latency request";
            return false;
        }

        LatencyMilliseconds = Math.Max(1, (int)(periodInFrames * 1000L / waveFormat.SampleRate));

        frameEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        Client.SetEventHandle(frameEvent.SafeWaitHandle.DangerousGetHandle());
        return true;
    }

    /// <summary>
    /// Gets the acoustic echo cancellation (AEC) reference control for this capture stream, or null
    /// if the endpoint does not support controlling the AEC reference endpoint. Use it to change the
    /// render endpoint used as the echo cancellation reference stream while recording.
    /// </summary>
    /// <remarks>
    /// Only available after <see cref="StartRecording"/> (or <see cref="CaptureAsync"/>) has
    /// initialized the audio client. Returns null before then. Requires Windows 11 build 22621 or later.
    /// </remarks>
    public AcousticEchoCancellationControl? AcousticEchoCancellationControl =>
        captureState == CaptureState.Stopped ? null : audioClient?.TryGetAcousticEchoCancellationControl();

    // Low latency and exclusive mode need a fixed endpoint (process loopback and default-device routing are
    // always shared, and are excluded from low latency by LowLatencyPreconditionReason and the builder
    // respectively), so the recreation paths that use them always have an MMDevice.
    private AudioClient RecreateAudioClient() =>
        (mmDevice ?? throw new InvalidOperationException("Cannot recreate the audio client without a fixed endpoint"))
            .CreateAudioClient();

    private void CaptureThread()
    {
        IntPtr mmcssHandle = IntPtr.Zero;
        Exception? exception = null;
        try
        {
            if (mmcssTaskName != null)
            {
                uint taskIndex = 0;
                mmcssHandle = NativeMethods.AvSetMmThreadCharacteristics(mmcssTaskName, ref taskIndex);
            }

            bytesPerFrame = waveFormat.BlockAlign;
            var capture = Client.AudioCaptureClient;

            Client.Start();

            // Avoid race condition where we stop immediately after starting
            if (captureState == CaptureState.Starting)
            {
                captureState = CaptureState.Capturing;
            }

            int waitMilliseconds = isUsingEventSync
                ? 3 * bufferMilliseconds
                : bufferMilliseconds / 2;

            while (captureState == CaptureState.Capturing)
            {
                if (isUsingEventSync && frameEvent != null)
                    frameEvent.WaitOne(waitMilliseconds, false);
                else
                    Thread.Sleep(waitMilliseconds);

                if (captureState != CaptureState.Capturing)
                    break;

                ReadAvailablePackets(capture);
            }
        }
        catch (Exception e)
        {
            exception = e;
        }
        finally
        {
            // The device may already be gone (e.g. unplugged, or the default device changed),
            // in which case Stop/Reset themselves fail. Never let cleanup mask the real exception
            // or, worse, throw an unhandled exception on the capture thread and tear down the whole
            // process — RecordingStopped must always fire so callers can recover (issue #672).
            SafeStopAndReset();
            captureState = CaptureState.Stopped;
            if (mmcssHandle != IntPtr.Zero)
                NativeMethods.AvRevertMmThreadCharacteristics(mmcssHandle);
            RaiseRecordingStopped(exception);
        }
    }

    /// <summary>
    /// Best-effort stop and reset of the audio client during teardown. A device that has been
    /// removed mid-capture fails these calls (AUDCLNT_E_DEVICE_INVALIDATED); the failure is not
    /// actionable here, and must not be allowed to escape and crash the capture thread.
    /// </summary>
    private void SafeStopAndReset()
    {
        try { audioClient?.Stop(); } catch { /* device already gone */ }
        try { audioClient?.Reset(); } catch { /* device already gone */ }
    }

    private void ReadAvailablePackets(AudioCaptureClient capture)
    {
        int packetSize = capture.GetNextPacketSize();
        while (packetSize > 0)
        {
            // Release the packet before asking for the next size: while it is held, GetNextPacketSize
            // reports the same packet again, which led to an extra, empty callback.
            using (var lease = capture.GetBufferLease(bytesPerFrame))
            {
                if ((lease.Flags & AudioClientBufferFlags.Silent) != 0)
                {
                    // WASAPI does not guarantee the buffer memory is zeroed for a silent packet — its
                    // contents are undefined and can be stale audio left over from a previous stream,
                    // which surfaces as a short tone/noise burst (typically on the first packet after
                    // Start, which is commonly flagged silent while capture ramps up). Deliver real
                    // silence of the same length instead of the raw buffer so listeners never see it.
                    var length = lease.Buffer.Length;
                    if (silenceBuffer.Length < length)
                        silenceBuffer = new byte[length];
                    DataAvailable?.Invoke(silenceBuffer.AsSpan(0, length), lease.Flags, lease.DevicePosition, lease.QPCPosition);
                }
                else
                {
                    DataAvailable?.Invoke(lease.Buffer, lease.Flags, lease.DevicePosition, lease.QPCPosition);
                }
            }

            packetSize = capture.GetNextPacketSize();
        }
    }

    private void RaiseRecordingStopped(Exception? e)
    {
        var handler = RecordingStopped;
        if (handler != null)
        {
            if (syncContext != null)
                syncContext.Post(_ => handler(this, new StoppedEventArgs(e)), null);
            else
                handler(this, new StoppedEventArgs(e));
        }
    }

    /// <summary>
    /// Dispose
    /// </summary>
    public void Dispose()
    {
        StopRecording();
        if (captureThread != Thread.CurrentThread)
            captureThread?.Join();
        audioClient?.Dispose();
        audioClient = null;
        frameEvent?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Async dispose.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        StopRecording();
        if (captureThread != null && captureThread != Thread.CurrentThread)
            await Task.Run(() => captureThread.Join());
        audioClient?.Dispose();
        audioClient = null;
        frameEvent?.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Delegate for zero-copy capture data events. The buffer is a <see cref="ReadOnlySpan{T}"/>
/// directly over the WASAPI buffer — only valid for the duration of the callback.
/// </summary>
/// <param name="buffer">The captured audio data. Copy it if you need to keep it.</param>
/// <param name="flags">Buffer flags from WASAPI (e.g. Silent).</param>
/// <param name="devicePosition">
/// The device position (in frames) at the start of this packet, as reported by
/// <c>IAudioCaptureClient::GetBuffer</c>. Useful for detecting gaps and aligning packets.
/// </param>
/// <param name="qpcPosition">
/// The QPC (QueryPerformanceCounter) value at the time the packet was captured, in
/// 100-nanosecond units. Use it to time-align captured audio against a wall clock.
/// </param>
public delegate void CaptureDataAvailableHandler(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition);

/// <summary>
/// A captured audio buffer suitable for async consumption (heap-allocated copy).
/// </summary>
public readonly struct AudioBuffer
{
    /// <summary>
    /// The captured audio data.
    /// </summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>
    /// Buffer flags from WASAPI (e.g. Silent).
    /// </summary>
    public AudioClientBufferFlags Flags { get; }

    /// <summary>
    /// Device position at time of capture.
    /// </summary>
    public long DevicePosition { get; }

    /// <summary>
    /// QPC position at time of capture (100-nanosecond units).
    /// </summary>
    public long QPCPosition { get; }

    internal AudioBuffer(byte[] data, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        Data = data;
        Flags = flags;
        DevicePosition = devicePosition;
        QPCPosition = qpcPosition;
    }
}
