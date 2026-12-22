using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Utils;
using System;
using System.Runtime.InteropServices;
using System.Threading;

// ReSharper disable once CheckNamespace
namespace NAudio.Wave;

/// <summary>
/// Support for playback using Wasapi
/// </summary>
[Obsolete("Use WasapiPlayerBuilder to create a WasapiPlayer instead. WasapiPlayer provides zero-copy buffers, MMCSS thread priority, and IAudioClient3 low-latency support.")]
public class WasapiOut : IWavePlayer, IWavePosition, IWaveLatency
{
    private AudioClient? audioClient;

    private AudioClient Client => audioClient ?? throw new ObjectDisposedException(nameof(WasapiOut));
    private readonly MMDevice mmDevice;
    private readonly AudioClientShareMode shareMode;
    private AudioRenderClient? renderClient;
    private IWaveProvider? sourceProvider;
    private int latencyMilliseconds;
    private int bufferFrameCount;
    private int bytesPerFrame;
    private readonly bool isUsingEventSync;
    private EventWaitHandle? frameEventWaitHandle;
    private readonly EventWaitHandle stopEventWaitHandle;
    private byte[] readBuffer = [];
    private volatile PlaybackState playbackState;
    private Thread? playThread;
    private readonly SynchronizationContext? syncContext;

    /// <summary>
    /// Playback Stopped
    /// </summary>
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    /// <summary>
    /// WASAPI Out shared mode, default
    /// </summary>
    public WasapiOut() :
        this(GetDefaultAudioEndpoint(), AudioClientShareMode.Shared, true, 200)
    {

    }

    /// <summary>
    /// WASAPI Out using default audio endpoint
    /// </summary>
    /// <param name="shareMode">ShareMode - shared or exclusive</param>
    /// <param name="latency">Desired latency in milliseconds</param>
    public WasapiOut(AudioClientShareMode shareMode, int latency) :
        this(GetDefaultAudioEndpoint(), shareMode, true, latency)
    {

    }

    /// <summary>
    /// WASAPI Out using default audio endpoint
    /// </summary>
    /// <param name="shareMode">ShareMode - shared or exclusive</param>
    /// <param name="useEventSync">true if sync is done with event. false use sleep.</param>
    /// <param name="latency">Desired latency in milliseconds</param>
    public WasapiOut(AudioClientShareMode shareMode, bool useEventSync, int latency) :
        this(GetDefaultAudioEndpoint(), shareMode, useEventSync, latency)
    {

    }

    /// <summary>
    /// Creates a new WASAPI Output
    /// </summary>
    /// <param name="device">Device to use</param>
    /// <param name="shareMode"></param>
    /// <param name="useEventSync">true if sync is done with event. false use sleep.</param>
    /// <param name="latency">Desired latency in milliseconds</param>
    public WasapiOut(MMDevice device, AudioClientShareMode shareMode, bool useEventSync, int latency)
    {
        audioClient = device.CreateAudioClient();
        mmDevice = device;
        this.shareMode = shareMode;
        isUsingEventSync = useEventSync;
        latencyMilliseconds = latency;
        syncContext = SynchronizationContext.Current;
        stopEventWaitHandle = new EventWaitHandle(false, EventResetMode.ManualReset);
        OutputWaveFormat = Client.MixFormat; // allow the user to query the default format for shared mode streams
    }

    private static MMDevice GetDefaultAudioEndpoint()
    {
        using var enumerator = new MMDeviceEnumerator();
        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
    }

    private void PlayThread()
    {
        Exception? exception = null;
        try
        {
            // Init sets both before Play can start this thread
            var playbackProvider = sourceProvider ?? throw new InvalidOperationException("Init must be called before Play");
            var render = renderClient ?? throw new InvalidOperationException("Init must be called before Play");

            // fill a whole buffer
            bufferFrameCount = Client.BufferSize;
            bytesPerFrame = OutputWaveFormat.Channels * OutputWaveFormat.BitsPerSample / 8;
            readBuffer = BufferHelpers.Ensure(readBuffer, bufferFrameCount * bytesPerFrame);
            if (FillBuffer(render, playbackProvider, bufferFrameCount))
            {
                // played a zero length stream - exit immediately
                return;
            }
            // to calculate buffer duration but does always seem to match latency
            // var bufferDurationMilliseconds = (bufferFrameCount * 1000) /OutputWaveFormat.SampleRate;
            // Create WaitHandle for sync
            // Event-driven Init always creates frameEventWaitHandle
            var frameEvent = frameEventWaitHandle;
            var waitHandles = isUsingEventSync && frameEvent != null
                ? new WaitHandle[] { frameEvent, stopEventWaitHandle }
                : null;
            var reachedEndOfStream = false;

            Client.Start();

            while (playbackState != PlaybackState.Stopped)
            {
                // If using Event Sync, Wait for notification from AudioClient or Sleep half latency
                if (waitHandles != null)
                {
                    WaitHandle.WaitAny(waitHandles, 3 * latencyMilliseconds, false);
                }
                else
                {
                    stopEventWaitHandle.WaitOne(latencyMilliseconds / 2, false);
                }

                // If still playing
                if (playbackState == PlaybackState.Playing)
                {
                    if (reachedEndOfStream)
                    {
                        if (shareMode == AudioClientShareMode.Exclusive || Client.CurrentPadding == 0)
                        {
                            break;
                        }
                        continue;
                    }

                    // See how much buffer space is available.
                    int numFramesPadding;
                    if (isUsingEventSync)
                    {
                        // In exclusive mode, always ask the max = bufferFrameCount = Client.BufferSize
                        numFramesPadding = (shareMode == AudioClientShareMode.Shared) ? Client.CurrentPadding : 0;
                    }
                    else
                    {
                        numFramesPadding = Client.CurrentPadding;
                    }
                    int numFramesAvailable = bufferFrameCount - numFramesPadding;
                    if (numFramesAvailable > 10)
                    {
                        if (FillBuffer(render, playbackProvider, numFramesAvailable))
                        {
                            reachedEndOfStream = true;
                        }
                    }
                }
            }
            if (playbackState == PlaybackState.Playing && reachedEndOfStream && shareMode == AudioClientShareMode.Exclusive)
            {
                // reached the end of input in exclusive mode, so keep the existing
                // behavior of waiting briefly for the last buffer to play
                Thread.Sleep(isUsingEventSync ? latencyMilliseconds : latencyMilliseconds / 2);
            }
        }
        catch (Exception e)
        {
            exception = e;
        }
        finally
        {
            // Always stop, reset and report Stopped, however the thread left the loop - reaching the
            // end of the source, an exception from Read, or the zero-length-stream early return above.
            // Otherwise PlaybackState stays Playing with no thread behind it (issue #1442).
            SafeStopAndReset();
            playbackState = PlaybackState.Stopped;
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

    private void RaisePlaybackStopped(Exception? e)
    {
        var handler = PlaybackStopped;
        if (handler != null)
        {
            if (syncContext == null)
            {
                handler(this, new StoppedEventArgs(e));
            }
            else
            {
                syncContext.Post(state => handler(this, new StoppedEventArgs(e)), null);
            }
        }
    }

    /// <summary>
    /// returns true if reached the end
    /// </summary>
    private bool FillBuffer(AudioRenderClient render, IWaveProvider playbackProvider, int frameCount)
    {
        var readLength = frameCount * bytesPerFrame;
        int read = playbackProvider.Read(readBuffer.AsSpan(0, readLength));
        if (read == 0)
        {
            return true;
        }
        // readBuffer is sized for the whole endpoint buffer, but GetBuffer only hands out
        // frameCount frames, so a provider that over-reports what it read must not be allowed
        // to make Marshal.Copy run past the end of the native region.
        read = Math.Min(read, readLength);
        var buffer = render.GetBuffer(frameCount);
        Marshal.Copy(readBuffer, 0, buffer, read);
        if (this.isUsingEventSync && this.shareMode == AudioClientShareMode.Exclusive)
        {
            if (read < readLength)
            {
                // need to zero the end of the buffer as we have to
                // pass frameCount
                unsafe
                {
                    byte* pByte = (byte*)buffer;
                    while (read < readLength)
                    {
                        pByte[read++] = 0;
                    }
                }
            }

            render.ReleaseBuffer(frameCount, AudioClientBufferFlags.None);
        }
        else
        {
            int actualFrameCount = read / bytesPerFrame;
            /*if (actualFrameCount != frameCount)
            {
                Debug.WriteLine($"WASAPI wanted {frameCount} frames, supplied {actualFrameCount}");
            }*/
            render.ReleaseBuffer(actualFrameCount, AudioClientBufferFlags.None);
        }
        return false;
    }

    /// <summary>
    /// Gets the current position in bytes from the wave output device.
    /// (n.b. this is not the same thing as the position within your reader
    /// stream)
    /// </summary>
    /// <returns>Position in bytes</returns>
    public long GetPosition()
    {
        ulong pos;
        switch (playbackState)
        {
            case PlaybackState.Stopped:
                return 0;
            case PlaybackState.Playing:
                pos = Client.AudioClockClient.AdjustedPosition;
                break;
            default: // PlaybackState.Paused
                Client.AudioClockClient.GetPosition(out pos, out _);
                break;
        }
        return ((long)pos * OutputWaveFormat.AverageBytesPerSecond) / (long)Client.AudioClockClient.Frequency;
    }

    /// <summary>
    /// Gets a <see cref="Wave.WaveFormat"/> instance indicating the format the hardware is using.
    /// </summary>
    public WaveFormat OutputWaveFormat { get; private set; }

    /// <inheritdoc/>
    /// <remarks>
    /// Uses the latency reported by <c>IAudioClient::GetStreamLatency</c> at <see cref="Init"/>
    /// time, falling back to the requested latency if the driver reported zero (as some
    /// Windows 10 builds do in shared mode).
    /// </remarks>
    public TimeSpan AverageLatency => TimeSpan.FromMilliseconds(latencyMilliseconds);

    /// <inheritdoc/>
    /// <remarks>
    /// Derived from <c>IAudioClient::GetCurrentPadding</c>: the count of frames still in the
    /// endpoint buffer corresponds directly to the delay between the most-recently-written
    /// sample and the play head. Returns <see cref="AverageLatency"/> when not playing.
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

    #region IWavePlayer Members

    /// <summary>
    /// Begin Playback
    /// </summary>
    public void Play()
    {
        if (playbackState != PlaybackState.Playing)
        {
            if (playbackState == PlaybackState.Stopped)
            {
                stopEventWaitHandle.Reset();
                playThread = new Thread(PlayThread)
                {
                    IsBackground = true,
                    Name = "NAudio WasapiOut Playback",
                };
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
    /// Stop playback and flush buffers
    /// </summary>
    public void Stop()
    {
        if (playbackState != PlaybackState.Stopped)
        {
            playbackState = PlaybackState.Stopped;
            stopEventWaitHandle.Set();
            playThread?.Join();
            playThread = null;
        }
    }

    /// <summary>
    /// Stop playback without flushing buffers
    /// </summary>
    public void Pause()
    {
        if (playbackState == PlaybackState.Playing)
        {
            playbackState = PlaybackState.Paused;
        }
    }

    /// <summary>
    /// Initialize for playing the specified wave stream
    /// </summary>
    /// <param name="waveProvider">IWaveProvider to play</param>
    public void Init(IWaveProvider waveProvider)
    {
        long latencyRefTimes = latencyMilliseconds * 10000L;
        OutputWaveFormat = waveProvider.WaveFormat;

        // allow auto sample rate conversion - works for shared mode
        var flags = AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        sourceProvider = waveProvider;

        if (shareMode == AudioClientShareMode.Exclusive)
        {
            flags = AudioClientStreamFlags.None;
            if (!Client.IsFormatSupported(shareMode, OutputWaveFormat, out WaveFormat? closestSampleRateFormat))
            {
                // The device won't take the source format natively. Adapt bit depth/channels (never the
                // sample rate) to a supported format if we can — this restores the most common NAudio 2
                // exclusive-mode case (e.g. a 32-bit float source on a 16/24-bit device) without the
                // resampler that NAudio 3 removed. A sample-rate mismatch still can't be handled here.
                var target = WasapiFormatAdaptation.FindSupportedExclusiveFormatAtSampleRate(Client, OutputWaveFormat);
                var adapted = target != null ? WasapiFormatAdaptation.AdaptProvider(waveProvider, target) : null;
                if (adapted == null || target == null)
                {
                    throw new NotSupportedException(
                        $"Exclusive-mode WasapiOut requires a natively-supported format. The source format " +
                        $"({OutputWaveFormat}) is not supported by the device and cannot be adapted without resampling" +
                        (closestSampleRateFormat != null ? $"; closest match: {closestSampleRateFormat}." : ".") +
                        " Resample upstream (e.g. with MediaFoundationResampler), use shared mode, or use WasapiPlayerBuilder.");
                }

                sourceProvider = adapted;
                OutputWaveFormat = target;
            }
        }

        // If using EventSync, setup is specific with shareMode
        if (isUsingEventSync)
        {
            // Init Shared or Exclusive
            if (shareMode == AudioClientShareMode.Shared)
            {
                // With EventCallBack and Shared, both latencies must be set to 0 (update - not sure this is true anymore)
                // 
                Client.Initialize(shareMode, AudioClientStreamFlags.EventCallback | flags, latencyRefTimes, 0,
                    OutputWaveFormat, Guid.Empty);

                // Windows 10 returns 0 from stream latency, resulting in maxing out CPU usage later
                var streamLatency = Client.StreamLatency;
                if (streamLatency != 0)
                {
                    // Get back the effective latency from AudioClient
                    latencyMilliseconds = (int)(streamLatency / 10000);
                }
            }
            else
            {
                try
                {
                    // With EventCallBack and Exclusive, both latencies must equals
                    Client.Initialize(shareMode, AudioClientStreamFlags.EventCallback | flags, latencyRefTimes, latencyRefTimes,
                                        OutputWaveFormat, Guid.Empty);
                }
                catch (COMException ex)
                {
                    // Starting with Windows 7, Initialize can return AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED for a render device.
                    // We should to initialize again.
                    if (ex.ErrorCode != AudioClientErrorCode.BufferSizeNotAligned)
                        throw;

                    // Calculate the new latency.
                    long newLatencyRefTimes = (long)(10000000.0 /
                        this.OutputWaveFormat.SampleRate *
                        Client.BufferSize + 0.5);

                    Client.Dispose();
                    this.audioClient = this.mmDevice.CreateAudioClient();
                    Client.Initialize(this.shareMode, AudioClientStreamFlags.EventCallback | flags,
                                        newLatencyRefTimes, newLatencyRefTimes, this.OutputWaveFormat, Guid.Empty);
                }
            }

            // Create the Wait Event Handle
            frameEventWaitHandle = new EventWaitHandle(false, EventResetMode.AutoReset);
            Client.SetEventHandle(frameEventWaitHandle.SafeWaitHandle.DangerousGetHandle());
        }
        else
        {
            // Normal setup for both sharedMode
            Client.Initialize(shareMode, flags, latencyRefTimes, 0,
                                OutputWaveFormat, Guid.Empty);
        }

        // Get the RenderClient
        renderClient = Client.AudioRenderClient;
    }

    /// <summary>
    /// Playback State
    /// </summary>
    public PlaybackState PlaybackState
    {
        get { return playbackState; }
    }

    /// <summary>
    /// Volume
    /// </summary>
    public float Volume
    {
        get
        {
            return mmDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        set
        {
            if (value < 0) throw new ArgumentOutOfRangeException("value", "Volume must be between 0.0 and 1.0");
            if (value > 1) throw new ArgumentOutOfRangeException("value", "Volume must be between 0.0 and 1.0");
            mmDevice.AudioEndpointVolume.MasterVolumeLevelScalar = value;
        }
    }

    /// <summary>
    /// Retrieve the AudioStreamVolume object for this audio stream
    /// </summary>
    /// <remarks>
    /// This returns the AudioStreamVolume object ONLY for shared audio streams.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// This is thrown when an exclusive audio stream is being used.
    /// </exception>
    public AudioStreamVolume AudioStreamVolume
    {
        get
        {
            if (shareMode == AudioClientShareMode.Exclusive)
            {
                throw new InvalidOperationException("AudioStreamVolume is ONLY supported for shared audio streams.");
            }
            return Client.AudioStreamVolume;
        }
    }

    #endregion

    #region IDisposable Members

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
        GC.SuppressFinalize(this);
        if (audioClient != null)
        {
            Stop();
            TakePlayThreadToJoin()?.Join();

            Client.Dispose();
            audioClient = null;
            renderClient = null;
        }

        stopEventWaitHandle.Dispose();
    }

    // Null when called on the play thread itself (a PlaybackStopped handler raised without a sync context).
    private Thread? TakePlayThreadToJoin()
    {
        var thread = playThread;
        playThread = null;
        return thread == Thread.CurrentThread ? null : thread;
    }

    #endregion
}
