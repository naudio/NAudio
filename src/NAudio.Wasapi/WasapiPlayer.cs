using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace NAudio.Wave;

/// <summary>
/// Modern WASAPI audio player with zero-copy buffer access, MMCSS thread priority,
/// and IAudioClient3 low-latency support. Created via <see cref="WasapiPlayerBuilder"/>.
/// </summary>
public class WasapiPlayer : IWavePlayer, IWavePosition, IWaveLatency, IAsyncDisposable
{
    private readonly MMDevice? mmDevice;
    private readonly string? deviceId;
    private readonly string? deviceFriendlyName;
    private readonly AudioClientShareMode shareMode;
    private readonly bool isUsingEventSync;
    private readonly AudioStreamCategory? audioCategory;
    private readonly string? mmcssTaskName;
    private readonly bool preferLowLatency;
    private readonly bool requireLowLatency;
    private readonly bool useRawMode;
    private readonly SynchronizationContext? syncContext;
    private readonly EventWaitHandle stopEvent = new(false, EventResetMode.ManualReset);

    private AudioClient? audioClient;

    private AudioClient Client => audioClient ?? throw new ObjectDisposedException(nameof(WasapiPlayer));
    private AudioRenderClient? renderClient;
    private int latencyMilliseconds;
    private int bufferFrameCount;
    private int bytesPerFrame;
    private EventWaitHandle? frameEvent;
    private Thread? playThread;
    private volatile PlaybackState playbackState;
    private IWaveProvider? waveProvider;

    /// <summary>
    /// Raised when playback stops, either because the source ended or an error occurred.
    /// If a <see cref="SynchronizationContext"/> was captured at construction, this event
    /// is raised on that context (e.g. the UI thread).
    /// </summary>
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    /// <summary>
    /// Current playback state.
    /// </summary>
    public PlaybackState PlaybackState => playbackState;

    /// <summary>
    /// The output format being sent to the audio device.
    /// </summary>
    public WaveFormat OutputWaveFormat { get; private set; }

    /// <summary>
    /// Whether IAudioClient3 low-latency shared mode is actually in use after <see cref="Init"/>.
    /// This is only ever true when <see cref="WasapiPlayerBuilder.WithLowLatency"/> was requested
    /// <em>and</em> the device, share mode, and source format allowed it. When low latency was
    /// requested but could not be honoured, playback silently falls back to standard shared mode
    /// and this remains false — check it to find out what you actually got.
    /// </summary>
    public bool LowLatencyActive { get; private set; }

    /// <summary>
    /// The latency in milliseconds actually in use after <see cref="Init"/>. In low-latency mode
    /// this is derived from the engine period the device granted, so it may differ from the value
    /// requested via <see cref="WasapiPlayerBuilder.WithLatency"/>.
    /// </summary>
    public int LatencyMilliseconds => latencyMilliseconds;

    /// <summary>
    /// When low latency was requested via <see cref="WasapiPlayerBuilder.WithLowLatency"/> but could
    /// not be honoured, a short human-readable explanation of why (e.g. a sample-rate mismatch that
    /// would require resampling). Null when low latency is active or was never requested.
    /// </summary>
    public string? LowLatencyUnavailableReason { get; private set; }

    /// <summary>
    /// The endpoint ID of the device this player was created on, captured at construction — the same
    /// string accepted by <see cref="MMDeviceEnumerator.GetDevice"/>. Persist it to reopen the same
    /// physical device later (for example after the endpoint is disabled and re-enabled, such as an
    /// HDMI display returning from standby).
    /// </summary>
    /// <remarks>
    /// Null when following the default device with automatic stream routing
    /// (<see cref="WasapiPlayerBuilder.WithDefaultDeviceStreamRouting"/>): there is no fixed endpoint,
    /// and Windows may transparently reroute the stream at any time. To discover the current default
    /// endpoint in that mode, resolve it yourself via
    /// <see cref="MMDeviceEnumerator.GetDefaultAudioEndpoint"/> and track changes with an
    /// <see cref="NAudio.CoreAudioApi.MMDeviceNotificationClient"/>.
    /// </remarks>
    public string? DeviceId => deviceId;

    /// <summary>
    /// The friendly name of the device this player was created on (e.g. "Speakers (Realtek High
    /// Definition Audio)"), captured at construction. Useful for display and logging. Null when
    /// following the default device with automatic stream routing — see <see cref="DeviceId"/>.
    /// </summary>
    public string? DeviceFriendlyName => deviceFriendlyName;

    #region Volume

    /// <summary>
    /// Gets or sets the session volume (0.0 to 1.0). This controls your application's
    /// volume as shown in the Windows volume mixer, without affecting other applications.
    /// Delegates to <see cref="SessionVolume"/>.
    /// </summary>
    public float Volume
    {
        get => SessionVolume.Volume;
        set
        {
            if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value), "Volume must be between 0.0 and 1.0");
            SessionVolume.Volume = value;
        }
    }

    /// <summary>
    /// Gets or sets the session mute state. This is the mute toggle for your application
    /// in the Windows volume mixer. Delegates to <see cref="SessionVolume"/>.
    /// </summary>
    public bool IsMuted
    {
        get => SessionVolume.Mute;
        set => SessionVolume.Mute = value;
    }

    /// <summary>
    /// Per-session volume and mute control. This is the volume slider shown for your
    /// application in the Windows volume mixer. Use this for simple volume/mute control
    /// that only affects your application.
    /// </summary>
    /// <remarks>
    /// When following the default device with automatic stream routing (no fixed endpoint) this is
    /// obtained from the audio client itself, so it is only available after <see cref="Init"/>.
    /// </remarks>
    public SimpleAudioVolume SessionVolume =>
        mmDevice != null
            ? mmDevice.AudioSessionManager.SimpleAudioVolume
            : Client.SimpleAudioVolume;

    /// <summary>
    /// Per-stream, per-channel volume control (0.0 to 1.0 per channel).
    /// Use this for balance, pan, or independent channel level adjustments.
    /// Only available in shared mode.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the player is using exclusive mode, where per-stream volume is not available.
    /// </exception>
    public AudioStreamVolume StreamVolume
    {
        get
        {
            if (shareMode == AudioClientShareMode.Exclusive)
                throw new InvalidOperationException(
                    "StreamVolume is not available in exclusive mode. " +
                    "Use DeviceVolume for endpoint-level control, or adjust levels in your audio pipeline before playback.");
            return Client.AudioStreamVolume;
        }
    }

    /// <summary>
    /// Device endpoint volume — controls the master volume for the audio device,
    /// affecting all applications playing through it. Includes per-channel levels,
    /// mute, volume step control, dB range information, and change notifications.
    /// Use with care: changes are system-wide and visible to the user.
    /// Available in both shared and exclusive modes.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when following the default device with automatic stream routing: there is no fixed
    /// endpoint, so endpoint-wide volume has no meaning. Use <see cref="Volume"/>/<see cref="SessionVolume"/>
    /// for per-application volume instead.
    /// </exception>
    public AudioEndpointVolume DeviceVolume => mmDevice != null
        ? mmDevice.AudioEndpointVolume
        : throw new InvalidOperationException(
            "DeviceVolume (endpoint-wide volume) is not available when following the default device " +
            "with automatic stream routing, because there is no fixed endpoint. Use Volume or " +
            "SessionVolume for per-application volume instead.");

    #endregion

    internal WasapiPlayer(MMDevice device, AudioClientShareMode shareMode, bool useEventSync,
        int latencyMilliseconds, AudioStreamCategory? audioCategory, string? mmcssTaskName,
        bool preferLowLatency, bool requireLowLatency, bool useRawMode = false)
    {
        mmDevice = device;
        deviceId = device.ID;
        deviceFriendlyName = device.FriendlyName;
        this.shareMode = shareMode;
        isUsingEventSync = useEventSync;
        this.latencyMilliseconds = latencyMilliseconds;
        this.audioCategory = audioCategory;
        this.mmcssTaskName = mmcssTaskName;
        this.preferLowLatency = preferLowLatency;
        this.requireLowLatency = requireLowLatency;
        this.useRawMode = useRawMode;
        syncContext = SynchronizationContext.Current;

        audioClient = device.CreateAudioClient();
        OutputWaveFormat = Client.MixFormat;
    }

    // Private constructor for automatic stream routing. The audio client is activated externally via
    // ActivateAudioInterfaceAsync against the default-render virtual endpoint, so there is no MMDevice.
    // Routing is standard shared mode only (exclusive and IAudioClient3 low latency are rejected by the
    // builder), which keeps every MMDevice.CreateAudioClient() recovery path out of the routed flow.
    private WasapiPlayer(AudioClient activatedClient, bool useEventSync, int latencyMilliseconds,
        AudioStreamCategory? audioCategory, string? mmcssTaskName, bool useRawMode)
    {
        mmDevice = null;
        shareMode = AudioClientShareMode.Shared;
        isUsingEventSync = useEventSync;
        this.latencyMilliseconds = latencyMilliseconds;
        this.audioCategory = audioCategory;
        this.mmcssTaskName = mmcssTaskName;
        preferLowLatency = false;
        requireLowLatency = false;
        this.useRawMode = useRawMode;
        syncContext = SynchronizationContext.Current;

        audioClient = activatedClient;
        OutputWaveFormat = Client.MixFormat;
    }

    internal static async Task<WasapiPlayer> CreateDefaultDeviceRoutingAsync(bool useEventSync,
        int latencyMilliseconds, AudioStreamCategory? audioCategory, string? mmcssTaskName, bool useRawMode)
    {
        // Automatic stream routing follows the default render device, re-routing transparently when
        // the default changes. Activation is asynchronous, hence the async factory.
        var activatedClient = await AudioClient.ActivateDefaultDeviceAsync(DataFlow.Render).ConfigureAwait(false);
        return new WasapiPlayer(activatedClient, useEventSync, latencyMilliseconds, audioCategory, mmcssTaskName, useRawMode);
    }

    /// <summary>
    /// Gets the current position in bytes from the wave output device.
    /// (This is not the same as the position within your reader stream.)
    /// </summary>
    public long GetPosition()
    {
        if (playbackState == PlaybackState.Stopped)
            return 0;

        ulong pos;
        if (playbackState == PlaybackState.Playing)
            pos = Client.AudioClockClient.AdjustedPosition;
        else
            Client.AudioClockClient.GetPosition(out pos, out _);

        return (long)pos * OutputWaveFormat.AverageBytesPerSecond
             / (long)Client.AudioClockClient.Frequency;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Uses the latency negotiated with the audio engine at <see cref="Init"/> time. For the
    /// <c>IAudioClient3</c> low-latency path this is the actual engine period selected by the
    /// driver, not the value originally requested.
    /// </remarks>
    public TimeSpan AverageLatency => TimeSpan.FromMilliseconds(latencyMilliseconds);

    /// <inheritdoc/>
    /// <remarks>
    /// Derived from <c>IAudioClient::GetCurrentPadding</c>, which reports frames still in the
    /// endpoint buffer waiting to be rendered. Falls back to <see cref="AverageLatency"/> when
    /// not playing or when the audio client has not yet been initialised.
    /// </remarks>
    public TimeSpan CurrentLatency
    {
        get
        {
            if (playbackState == PlaybackState.Stopped || OutputWaveFormat == null)
                return AverageLatency;
            try
            {
                int padding = Client.CurrentPadding;
                return TimeSpan.FromSeconds(padding / (double)OutputWaveFormat.SampleRate);
            }
            catch (COMException)
            {
                // Racing with Stop / device removal; fall back to the steady-state estimate.
                return AverageLatency;
            }
        }
    }

    /// <summary>
    /// The device's preferred mix format (shared mode). This is always supported in shared mode.
    /// </summary>
    public WaveFormat DeviceMixFormat => Client.MixFormat;

    /// <summary>
    /// Checks whether the specified format is supported by the device in the current share mode.
    /// </summary>
    /// <param name="format">The format to check.</param>
    /// <param name="closestMatch">In shared mode, the closest supported format if the exact format isn't supported. Always null in exclusive mode.</param>
    /// <returns>True if the format is supported.</returns>
    public bool IsFormatSupported(WaveFormat format, out WaveFormat? closestMatch)
    {
        return Client.IsFormatSupported(shareMode, format, out closestMatch);
    }

    /// <summary>
    /// Checks whether the specified format is supported by the device in the current share mode.
    /// </summary>
    public bool IsFormatSupported(WaveFormat format)
    {
        return Client.IsFormatSupported(shareMode, format);
    }

    /// <summary>
    /// Reports, without opening the stream, what <see cref="Init"/> would do for a source of the given
    /// format: whether playback is possible at all, whether low latency would actually engage, the
    /// format the device would receive, and any latency-free conversions (bit depth / channels) that
    /// would be inserted. Call this before <see cref="Init"/> to validate the chosen options.
    /// </summary>
    /// <param name="sourceFormat">The format of the source you intend to play.</param>
    public WasapiPlaybackCapability GetPlaybackCapability(WaveFormat sourceFormat)
    {
        if (shareMode == AudioClientShareMode.Exclusive)
        {
            if (Client.IsFormatSupported(AudioClientShareMode.Exclusive, sourceFormat))
                return new WasapiPlaybackCapability(true, AudioClientShareMode.Exclusive, false,
                    sourceFormat, Array.Empty<string>(), latencyMilliseconds, null);

            var target = WasapiFormatAdaptation.FindSupportedExclusiveFormatAtSampleRate(Client, sourceFormat);
            if (target != null)
            {
                var conversions = new List<string>();
                WasapiFormatAdaptation.TryDescribeAdaptation(sourceFormat, target, conversions);
                return new WasapiPlaybackCapability(true, AudioClientShareMode.Exclusive, false,
                    target, conversions, latencyMilliseconds, null);
            }

            return new WasapiPlaybackCapability(false, AudioClientShareMode.Exclusive, false,
                sourceFormat, Array.Empty<string>(), 0,
                $"The device supports no exclusive-mode format at {sourceFormat.SampleRate} Hz; playback would require resampling.");
        }

        // Shared mode. Attempt the low-latency plan first.
        if (preferLowLatency && Client.SupportsAudioClient3)
        {
            var mixFormat = Client.MixFormat;
            var conversions = new List<string>();
            if (WasapiFormatAdaptation.TryDescribeAdaptation(sourceFormat, mixFormat, conversions))
                return new WasapiPlaybackCapability(true, AudioClientShareMode.Shared, true,
                    mixFormat, conversions, EstimateLowLatencyMilliseconds(mixFormat), null);

            var reason = sourceFormat.SampleRate != mixFormat.SampleRate
                ? $"source sample rate {sourceFormat.SampleRate} Hz does not match the engine mix rate {mixFormat.SampleRate} Hz (would require resampling)"
                : $"source format could not be adapted to the engine mix format ({mixFormat}) without resampling";
            return new WasapiPlaybackCapability(true, AudioClientShareMode.Shared, false,
                sourceFormat, Array.Empty<string>(), latencyMilliseconds, reason);
        }

        // Standard shared mode — the engine converts everything (including sample rate) via AutoConvertPcm.
        return new WasapiPlaybackCapability(true, AudioClientShareMode.Shared, false,
            sourceFormat, Array.Empty<string>(), latencyMilliseconds, null);
    }

    /// <summary>
    /// Estimates the latency the IAudioClient3 low-latency path would achieve for the given format,
    /// from the engine's minimum supported period. Falls back to the configured latency on error.
    /// </summary>
    private int EstimateLowLatencyMilliseconds(WaveFormat mixFormat)
    {
        try
        {
            var period = Client.GetSharedModeEnginePeriod(mixFormat).ChooseLowestLatencyPeriod();
            return Math.Max(1, (int)(period * 1000L / mixFormat.SampleRate));
        }
        catch (COMException)
        {
            return latencyMilliseconds;
        }
    }

    /// <summary>
    /// Finds a supported exclusive-mode format for this device, trying the preferred format first,
    /// then falling back through standard sample rates, bit depths, and multi-channel speaker
    /// configurations from the Windows Driver Kit (ksmedia.h).
    /// Use this to discover what format to provide to <see cref="Init"/> when using exclusive mode.
    /// </summary>
    /// <param name="preferredFormat">The format you'd ideally like to use.</param>
    /// <returns>A supported <see cref="WaveFormatExtensible"/>, or null if no supported format was found.</returns>
    public WaveFormatExtensible? GetSupportedExclusiveFormat(WaveFormat preferredFormat)
    {
        var deviceSampleRate = Client.MixFormat.SampleRate;
        var deviceChannels = Client.MixFormat.Channels;

        var sampleRatesToTry = new List<int> { preferredFormat.SampleRate };
        if (!sampleRatesToTry.Contains(deviceSampleRate)) sampleRatesToTry.Add(deviceSampleRate);
        if (!sampleRatesToTry.Contains(44100)) sampleRatesToTry.Add(44100);
        if (!sampleRatesToTry.Contains(48000)) sampleRatesToTry.Add(48000);

        var channelCountsToTry = new List<int> { preferredFormat.Channels };
        if (!channelCountsToTry.Contains(deviceChannels)) channelCountsToTry.Add(deviceChannels);
        if (!channelCountsToTry.Contains(2)) channelCountsToTry.Add(2);

        var bitDepthsToTry = new List<int> { preferredFormat.BitsPerSample };
        if (!bitDepthsToTry.Contains(32)) bitDepthsToTry.Add(32);
        if (!bitDepthsToTry.Contains(24)) bitDepthsToTry.Add(24);
        if (!bitDepthsToTry.Contains(16)) bitDepthsToTry.Add(16);

        // Channel mask 0 uses the WaveFormatExtensible default (sequential bit-shift),
        // which covers stereo, 3.0, 3.1, and the obsolete 5.1/7.1 layouts.
        // Additional masks from ksmedia.h cover standard speaker configurations.
        var channelMasksToTry = new List<int> { 0 };
        if (channelCountsToTry.Contains(1)) channelMasksToTry.Add(0x0004); // 1.0: FC        (KSAUDIO_SPEAKER_MONO)
        if (channelCountsToTry.Contains(2)) channelMasksToTry.Add(0x000C); // 1.1: FC|LFE    (KSAUDIO_SPEAKER_1POINT1)
        if (channelCountsToTry.Contains(3)) channelMasksToTry.Add(0x000B); // 2.1: FL|FR|LFE (KSAUDIO_SPEAKER_2POINT1)
        if (channelCountsToTry.Contains(4))
        {
            channelMasksToTry.Add(0x0033); // 4.0: FL|FR|BL|BR (KSAUDIO_SPEAKER_QUAD)
            channelMasksToTry.Add(0x0107); // 4.0: FL|FR|FC|BC (KSAUDIO_SPEAKER_SURROUND)
        }
        if (channelCountsToTry.Contains(5)) channelMasksToTry.Add(0x0607); // 5.0: FL|FR|FC|SL|SR           (KSAUDIO_SPEAKER_5POINT0)
        if (channelCountsToTry.Contains(6)) channelMasksToTry.Add(0x060F); // 5.1: FL|FR|FC|LFE|SL|SR       (KSAUDIO_SPEAKER_5POINT1_SURROUND)
        if (channelCountsToTry.Contains(7)) channelMasksToTry.Add(0x0637); // 7.0: FL|FR|FC|BL|BR|SL|SR     (KSAUDIO_SPEAKER_7POINT0)
        if (channelCountsToTry.Contains(8)) channelMasksToTry.Add(0x063F); // 7.1: FL|FR|FC|LFE|BL|BR|SL|SR (KSAUDIO_SPEAKER_7POINT1_SURROUND)

        foreach (var sampleRate in sampleRatesToTry)
        {
            foreach (var channelCount in channelCountsToTry)
            {
                foreach (var bitDepth in bitDepthsToTry)
                {
                    foreach (var channelMask in channelMasksToTry)
                    {
                        var format = new WaveFormatExtensible(sampleRate, bitDepth, channelCount, channelMask);
                        if (Client.IsFormatSupported(AudioClientShareMode.Exclusive, format))
                            return format;
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Initialize for playing the specified audio source.
    /// </summary>
    /// <remarks>
    /// The source's bit depth and channel count are adapted automatically (without resampling) to a
    /// format the device supports: in standard shared mode the audio engine does this for you; in
    /// exclusive and IAudioClient3 low-latency modes <see cref="WasapiPlayer"/> inserts the necessary
    /// conversion (PCM↔float, mono↔stereo). Sample rate is never changed — converting it would add
    /// latency — so exclusive mode throws if the device cannot accept the source's sample rate, and
    /// low latency silently falls back to standard shared mode (see <see cref="LowLatencyActive"/> and
    /// <see cref="LowLatencyUnavailableReason"/>). When the source already matches the device format,
    /// playback is zero-copy with no conversion inserted.
    /// </remarks>
    public void Init(IWaveProvider source)
    {
        waveProvider = source;
        InitializeAudioClient(source);
    }


    /// <summary>
    /// Applies the requested audio category and/or raw stream option via IAudioClient2. Must be called
    /// before <see cref="AudioClient.Initialize"/> — and again after any <see cref="audioClient"/>
    /// recreation, since a fresh client starts with default (processed) properties. Raw mode bypasses the
    /// system signal-processing (audio enhancements) pipeline; unlike a bare category request a silent
    /// no-op would defeat the purpose, so it is an error if the device has no IAudioClient2 (the routed
    /// and exclusive endpoints used here do, so this only bites genuinely legacy devices).
    /// </summary>
    private void ApplyClientProperties()
    {
        if (useRawMode && !Client.SupportsAudioClient2)
            throw new InvalidOperationException(
                "Raw mode requires IAudioClient2, which this device does not support.");

        if ((audioCategory.HasValue || useRawMode) && Client.SupportsAudioClient2)
        {
            Client.SetClientProperties(
                audioCategory ?? AudioStreamCategory.Other,
                useRawMode ? AudioClientStreamOptions.Raw : AudioClientStreamOptions.None);
        }
    }

    private void InitializeAudioClient(IWaveProvider source)
    {
        var sourceFormat = source.WaveFormat;
        long latencyRefTimes = latencyMilliseconds * 10000L;
        OutputWaveFormat = sourceFormat;

        ApplyClientProperties();

        if (shareMode == AudioClientShareMode.Exclusive)
        {
            // Exclusive mode does no conversion in the engine: pick a device-supported format at the
            // source's sample rate and adapt bit depth/channels to it (throwing if that's impossible).
            ConfigureExclusiveFormat(source);
            if (isUsingEventSync)
                InitializeWithEventSync(AudioClientStreamFlags.None, latencyRefTimes);
            else
                Client.Initialize(shareMode, AudioClientStreamFlags.None, latencyRefTimes, 0, OutputWaveFormat, Guid.Empty);
            renderClient = Client.AudioRenderClient;
            return;
        }

        // Shared mode. Try the IAudioClient3 low-latency path first, adapting bit depth/channels to
        // the engine mix format if the sample rate already matches.
        if (preferLowLatency)
        {
            if (Client.SupportsAudioClient3 && TryConfigureLowLatency(source))
            {
                LowLatencyActive = true;
                return;
            }

            // Not honoured. Record why (TryConfigureLowLatency sets the reason when it was tried).
            if (!Client.SupportsAudioClient3)
                LowLatencyUnavailableReason = "IAudioClient3 is not supported on this device (requires Windows 10 version 1607 or later)";

            if (requireLowLatency)
                throw new InvalidOperationException(
                    $"Low latency was required but could not be honoured: {LowLatencyUnavailableReason}. " +
                    "Call GetPlaybackCapability before Init to check, request WithLowLatency() without required, or use standard shared mode.");
        }

        // Standard shared mode. AutoConvertPcm lets the audio engine handle ALL adaptation, including
        // sample-rate conversion, so the source is passed through unchanged.
        OutputWaveFormat = sourceFormat;
        var flags = AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        if (isUsingEventSync)
            InitializeWithEventSync(flags, latencyRefTimes);
        else
            Client.Initialize(shareMode, flags, latencyRefTimes, 0, OutputWaveFormat, Guid.Empty);

        renderClient = Client.AudioRenderClient;
    }

    /// <summary>
    /// Configures the IAudioClient3 low-latency shared stream, adapting the source to the engine mix
    /// format (bit depth/channels only — never sample rate). Returns false, restoring the original
    /// source provider and recording <see cref="LowLatencyUnavailableReason"/>, when low latency
    /// can't be honoured; the caller then falls back to standard shared mode.
    /// </summary>
    private bool TryConfigureLowLatency(IWaveProvider source)
    {
        var sourceFormat = source.WaveFormat;
        var mixFormat = Client.MixFormat;
        var adapted = WasapiFormatAdaptation.AdaptProvider(source, mixFormat);
        if (adapted == null)
        {
            LowLatencyUnavailableReason = sourceFormat.SampleRate != mixFormat.SampleRate
                ? $"source sample rate {sourceFormat.SampleRate} Hz does not match the engine mix rate {mixFormat.SampleRate} Hz (would require resampling)"
                : $"source format could not be adapted to the engine mix format ({mixFormat}) without resampling";
            return false;
        }

        waveProvider = adapted;
        OutputWaveFormat = mixFormat;
        if (TryInitializeLowLatency())
            return true;

        // The engine declined; revert so the standard shared path runs against the original source.
        waveProvider = source;
        LowLatencyUnavailableReason = "the audio engine declined the low-latency request";
        return false;
    }

    /// <summary>
    /// Resolves and applies a device-supported exclusive-mode format for the source, adapting bit
    /// depth and channels (never sample rate) where needed.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Thrown when the device cannot accept the source's sample rate in exclusive mode, which would
    /// require resampling.
    /// </exception>
    private void ConfigureExclusiveFormat(IWaveProvider source)
    {
        var sourceFormat = source.WaveFormat;
        // Native, zero-copy match?
        if (Client.IsFormatSupported(AudioClientShareMode.Exclusive, sourceFormat))
        {
            OutputWaveFormat = sourceFormat;
            return;
        }

        // A supported format at the SAME sample rate that we can reach by bit-depth/channel conversion.
        var target = WasapiFormatAdaptation.FindSupportedExclusiveFormatAtSampleRate(Client, sourceFormat);
        if (target != null)
        {
            var adapted = WasapiFormatAdaptation.AdaptProvider(source, target);
            if (adapted != null)
            {
                waveProvider = adapted;
                OutputWaveFormat = target;
                return;
            }
        }

        throw new NotSupportedException(
            $"The device does not support the source format ({sourceFormat}) in exclusive mode, and it " +
            "cannot be adapted without resampling (the device requires a different sample rate). " +
            "Resample to a supported sample rate first, or use shared mode.");
    }

    /// <summary>
    /// Performs the IAudioClient3 low-latency COM initialization against <see cref="OutputWaveFormat"/>,
    /// which the caller (<see cref="TryConfigureLowLatency"/>) has already resolved to the engine mix
    /// format. Returns false (leaving a fresh <see cref="audioClient"/> ready for the standard path)
    /// if the engine declines.
    /// </summary>
    /// <remarks>
    /// IAudioClient3 shared low-latency does <em>no</em> format conversion: per the API contract the
    /// only supported stream flag is <see cref="AudioClientStreamFlags.EventCallback"/>, and the only
    /// format the engine accepts is its own current mix format — which is why
    /// <see cref="TryConfigureLowLatency"/> resolves the source to the mix format before calling here.
    /// <para>
    /// Note that shared-mode <see cref="AudioClient.IsFormatSupported(AudioClientShareMode, WaveFormat)"/>
    /// is <em>not</em> a usable gate: it reports success for any format the shared-mode converter can
    /// handle (i.e. almost anything), but InitializeSharedAudioStream bypasses that converter.
    /// </para>
    /// </remarks>
    private bool TryInitializeLowLatency()
    {
        // Defensive assertion: TryConfigureLowLatency has already resolved OutputWaveFormat to the
        // mix format, which is the only format InitializeSharedAudioStream accepts.
        if (!OutputWaveFormat.Equals(Client.MixFormat))
            return false;

        AudioClientPeriodInfo periodInfo;
        try
        {
            periodInfo = Client.GetSharedModeEnginePeriod(OutputWaveFormat);
        }
        catch (COMException)
        {
            return false;
        }

        var periodInFrames = periodInfo.ChooseLowestLatencyPeriod();

        try
        {
            Client.InitializeSharedAudioStream(
                AudioClientStreamFlags.EventCallback,
                periodInFrames, OutputWaveFormat, Guid.Empty);
        }
        catch (COMException)
        {
            // The engine declined this period/format combination. The client may be in a partially
            // initialized state, so recreate it before the standard path runs — re-applying the client
            // properties (e.g. raw mode) the fresh client would otherwise have lost.
            Client.Dispose();
            audioClient = RecreateAudioClient();
            ApplyClientProperties();
            return false;
        }

        latencyMilliseconds = (int)(periodInFrames * 1000L / OutputWaveFormat.SampleRate);
        if (latencyMilliseconds < 1) latencyMilliseconds = 1;

        frameEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        Client.SetEventHandle(frameEvent.SafeWaitHandle.DangerousGetHandle());
        renderClient = Client.AudioRenderClient;
        return true;
    }

    // Low latency and exclusive mode are only offered on a fixed endpoint (the routing builder rejects
    // both), so the client-recreation paths that use them always have an MMDevice.
    private AudioClient RecreateAudioClient() =>
        (mmDevice ?? throw new InvalidOperationException("Cannot recreate the audio client without a fixed endpoint"))
            .CreateAudioClient();

    private void InitializeWithEventSync(AudioClientStreamFlags flags, long latencyRefTimes)
    {
        if (shareMode == AudioClientShareMode.Shared)
        {
            Client.Initialize(shareMode, AudioClientStreamFlags.EventCallback | flags,
                latencyRefTimes, 0, OutputWaveFormat, Guid.Empty);

            var streamLatency = Client.StreamLatency;
            if (streamLatency != 0)
                latencyMilliseconds = (int)(streamLatency / 10000);
        }
        else
        {
            try
            {
                Client.Initialize(shareMode, AudioClientStreamFlags.EventCallback | flags,
                    latencyRefTimes, latencyRefTimes, OutputWaveFormat, Guid.Empty);
            }
            catch (COMException ex) when (ex.ErrorCode == AudioClientErrorCode.BufferSizeNotAligned)
            {
                long newLatencyRefTimes = (long)(10000000.0 / OutputWaveFormat.SampleRate * Client.BufferSize + 0.5);
                Client.Dispose();
                audioClient = RecreateAudioClient();
                ApplyClientProperties();
                Client.Initialize(shareMode, AudioClientStreamFlags.EventCallback | flags,
                    newLatencyRefTimes, newLatencyRefTimes, OutputWaveFormat, Guid.Empty);
            }
        }

        frameEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        Client.SetEventHandle(frameEvent.SafeWaitHandle.DangerousGetHandle());
        renderClient = Client.AudioRenderClient;
    }

    /// <summary>
    /// Begin playback.
    /// </summary>
    public void Play()
    {
        if (playbackState != PlaybackState.Playing)
        {
            if (playbackState == PlaybackState.Stopped)
            {
                stopEvent.Reset();
                playThread = new Thread(PlayThread) { IsBackground = true, Name = "NAudio WasapiPlayer Playback" };
                playbackState = PlaybackState.Playing;
                playThread.Start();
            }
            else
            {
                playbackState = PlaybackState.Playing;
            }
        }
    }

    /// <summary>
    /// Stop playback and flush buffers.
    /// </summary>
    public void Stop()
    {
        if (playbackState != PlaybackState.Stopped)
        {
            playbackState = PlaybackState.Stopped;
            stopEvent.Set();
            playThread?.Join();
            playThread = null;
        }
    }

    /// <summary>
    /// Pause playback without flushing buffers.
    /// </summary>
    public void Pause()
    {
        if (playbackState == PlaybackState.Playing)
            playbackState = PlaybackState.Paused;
    }

    private void PlayThread()
    {
        IntPtr mmcssHandle = IntPtr.Zero;
        Exception? exception = null;
        try
        {
            // Elevate thread priority via MMCSS
            if (mmcssTaskName != null)
            {
                uint taskIndex = 0;
                mmcssHandle = NativeMethods.AvSetMmThreadCharacteristics(mmcssTaskName, ref taskIndex);
            }

            bufferFrameCount = Client.BufferSize;
            bytesPerFrame = OutputWaveFormat.BlockAlign;

            // Init sets both before Play can start this thread
            var render = renderClient ?? throw new InvalidOperationException("Init must be called before Play");
            var provider = waveProvider ?? throw new InvalidOperationException("Init must be called before Play");

            // Fill the initial buffer
            if (FillBuffer(render, provider, bufferFrameCount))
                return;

            // Event-driven initialization always creates frameEvent
            var waitHandles = frameEvent != null
                ? new WaitHandle[] { frameEvent, stopEvent }
                : null;

            Client.Start();

            var reachedEndOfStream = false;
            while (playbackState != PlaybackState.Stopped)
            {
                if (waitHandles != null)
                {
                    WaitHandle.WaitAny(waitHandles, 3 * latencyMilliseconds, false);
                }
                else
                {
                    stopEvent.WaitOne(latencyMilliseconds / 2, false);
                }

                if (playbackState == PlaybackState.Playing)
                {
                    if (reachedEndOfStream)
                    {
                        if (shareMode == AudioClientShareMode.Exclusive || Client.CurrentPadding == 0)
                            break;
                        continue;
                    }

                    int numFramesPadding = (isUsingEventSync && shareMode == AudioClientShareMode.Exclusive)
                        ? 0
                        : Client.CurrentPadding;
                    int numFramesAvailable = bufferFrameCount - numFramesPadding;
                    if (numFramesAvailable > 10)
                    {
                        if (FillBuffer(render, provider, numFramesAvailable))
                            reachedEndOfStream = true;
                    }
                }
            }
        }
        catch (Exception e)
        {
            exception = e;
        }
        finally
        {
            // Teardown belongs here rather than at the end of the try block: the thread also leaves
            // without running that far when the source's Read throws, or when the source ends before
            // the first buffer is filled. Leaving the client running - or the state reporting Playing -
            // strands the player: a later Play() then asks for more frames than the buffer has free and
            // fails with AUDCLNT_E_BUFFER_TOO_LARGE, and callers polling PlaybackState never see it
            // stop (issue #1442).
            SafeStopAndReset();
            playbackState = PlaybackState.Stopped;
            if (mmcssHandle != IntPtr.Zero)
                NativeMethods.AvRevertMmThreadCharacteristics(mmcssHandle);
            RaisePlaybackStopped(exception);
        }
    }

    /// <summary>
    /// Best-effort stop and reset of the audio client during teardown. A device that has been
    /// removed mid-playback fails these calls (AUDCLNT_E_DEVICE_INVALIDATED); the failure is not
    /// actionable here, and must not mask the real exception or escape and kill the play thread.
    /// </summary>
    private void SafeStopAndReset()
    {
        try { audioClient?.Stop(); } catch { /* device already gone */ }
        try { audioClient?.Reset(); } catch { /* device already gone */ }
    }

    /// <summary>
    /// Fills the WASAPI render buffer directly from the audio source using Span (zero-copy).
    /// Returns true if the source has ended.
    /// </summary>
    private bool FillBuffer(AudioRenderClient render, IWaveProvider provider, int frameCount)
    {
        using var lease = render.GetBufferLease(frameCount, bytesPerFrame);
        int bytesRead = provider.Read(lease.Buffer);
        if (bytesRead == 0)
        {
            lease.Release(0, AudioClientBufferFlags.Silent);
            return true;
        }

        int framesRead = bytesRead / bytesPerFrame;
        if (isUsingEventSync && shareMode == AudioClientShareMode.Exclusive)
        {
            // In exclusive event mode, must release the full frame count
            if (bytesRead < frameCount * bytesPerFrame)
                lease.Buffer.Slice(bytesRead).Clear();
            lease.Release(frameCount);
        }
        else
        {
            lease.Release(framesRead);
        }
        return false;
    }

    private void RaisePlaybackStopped(Exception? e)
    {
        var handler = PlaybackStopped;
        if (handler != null)
        {
            if (syncContext != null)
                syncContext.Post(_ => handler(this, new StoppedEventArgs(e)), null);
            else
                handler(this, new StoppedEventArgs(e));
        }
    }

    /// <summary>
    /// Stops playback, waits for the playback thread to exit, and releases all resources.
    /// </summary>
    /// <remarks>
    /// When the <see cref="PlaybackStopped"/> event is posted to a captured <see cref="System.Threading.SynchronizationContext"/>,
    /// this does not wait for the handler to run. If called from a handler raised on the playback thread itself,
    /// it does not wait for that thread, so it can be called from the handler without deadlocking.
    /// </remarks>
    public void Dispose()
    {
        Stop();
        TakePlayThreadToJoin()?.Join();
        DisposeCore();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Stops playback without blocking the calling thread, then releases all resources.
    /// Prefer this over <see cref="Dispose()"/> in async or UI contexts where blocking is undesirable.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (playbackState != PlaybackState.Stopped)
        {
            playbackState = PlaybackState.Stopped;
            stopEvent.Set();
        }
        var thread = TakePlayThreadToJoin();
        if (thread != null)
        {
            await Task.Run(() => thread.Join());
        }
        DisposeCore();
        GC.SuppressFinalize(this);
    }

    // Null when called on the play thread itself (a PlaybackStopped handler raised without a sync context).
    private Thread? TakePlayThreadToJoin()
    {
        var thread = playThread;
        playThread = null;
        return thread == Thread.CurrentThread ? null : thread;
    }

    private void DisposeCore()
    {
        audioClient?.Dispose();
        audioClient = null;
        renderClient = null;
        stopEvent.Dispose();
        frameEvent?.Dispose();
    }
}
