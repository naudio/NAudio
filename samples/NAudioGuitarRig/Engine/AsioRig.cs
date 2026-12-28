using System;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>Plays a guitar through a <see cref="RigChain"/> live over ASIO.</summary>
public sealed class AsioRig : IDisposable
{
    /// <summary>NAM captures are trained at this rate, so running at it avoids resampling.</summary>
    public const int PreferredSampleRate = 48000;

    private readonly RigChain chain;
    private AsioDevice? device;
    private float[] stereo = [];
    private int loudFrames;
    private volatile bool feedbackDetected;

    public AsioRig(RigChain chain)
    {
        this.chain = chain;
    }

    /// <summary>Raised, on any thread, when the driver asks to be restarted: call <see cref="Restart"/>.</summary>
    public event EventHandler? RestartRequested;

    /// <summary>Raised, on any thread, when audio stops because of an error: call <see cref="Stop"/>.</summary>
    public event EventHandler<Exception>? Failed;

    public bool IsRunning => device?.State == AsioDeviceState.Running;

    public PerformanceMeter Meter { get; private set; } = new(checkArrival: true);

    public int BufferFrames => device?.FramesPerBuffer ?? 0;

    /// <summary>The input plus output latency that the driver reports.</summary>
    public double LatencyMilliseconds => device == null
        ? 0
        : 1000.0 * (device.InputLatencySamples + device.OutputLatencySamples) / chain.SampleRate;

    /// <param name="driverName">The ASIO driver to open.</param>
    /// <param name="inputChannel">Zero-based input that the guitar is plugged into.</param>
    /// <param name="bufferSize">Buffer size in frames, or null for the driver's preferred size.</param>
    public void Start(string driverName, int inputChannel, int? bufferSize)
    {
        Stop();
        try
        {
            device = Open(driverName);
            var capabilities = device.Capabilities;
            if (inputChannel < 0 || inputChannel >= capabilities.NbInputChannels)
                throw new InvalidOperationException($"This device has {capabilities.NbInputChannels} input(s), so there is no input {inputChannel + 1}.");
            if (bufferSize is { } size && (size < capabilities.BufferMinSize || size > capabilities.BufferMaxSize))
                throw new InvalidOperationException($"This device accepts buffers from {capabilities.BufferMinSize} to {capabilities.BufferMaxSize} samples.");

            device.InitDuplex(new AsioDuplexOptions
            {
                InputChannels = [inputChannel],
                OutputChannels = capabilities.NbOutputChannels > 1 ? [0, 1] : [0],
                SampleRate = device.IsSampleRateSupported(PreferredSampleRate) ? PreferredSampleRate : null,
                BufferSize = bufferSize,
                Processor = OnBuffer,
            });
            device.DriverResetRequest += (_, _) => RestartRequested?.Invoke(this, EventArgs.Empty);
            device.Stopped += (_, e) =>
            {
                if (e.Exception != null)
                    Failed?.Invoke(this, e.Exception);
            };
            Run(device);
        }
        catch
        {
            Stop();
            throw;
        }
    }

    /// <summary>Recovers after the driver's settings change.</summary>
    public void Restart()
    {
        if (device == null)
            return;
        device.Stop();
        device.Reinitialize();
        Run(device);
    }

    public void Stop()
    {
        if (device == null)
            return;
        device.Dispose(); // stops the driver first
        device = null;
        chain.End();
    }

    /// <summary>True once after sustained full-scale output made the rig mute itself.</summary>
    public bool TakeFeedbackDetected()
    {
        var detected = feedbackDetected;
        if (detected)
            feedbackDetected = false;
        return detected;
    }

    public void Dispose() => Stop();

    /// <summary>
    /// Opens the driver. ASIO lists every installed driver whether or not its hardware is
    /// there, and most report a missing device, one in use and a fault in the same way: they
    /// just refuse to start. So the message covers the likely causes.
    /// </summary>
    private static AsioDevice Open(string driverName)
    {
        try
        {
            return AsioDevice.Open(driverName);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"{driverName} would not open. Check that it is connected, switched on and not in use by another app.", ex);
        }
    }

    private void Run(AsioDevice asio)
    {
        chain.Begin(asio.CurrentSampleRate);
        stereo = new float[asio.FramesPerBuffer * 2];
        loudFrames = 0;
        Meter = new PerformanceMeter(checkArrival: true);
        asio.Start();
    }

    private void OnBuffer(in AsioProcessBuffers buffers)
    {
        var meter = Meter;
        meter.Begin();
        var mix = stereo.AsSpan(0, buffers.Frames * 2);
        chain.Process(buffers.GetInput(0), mix);

        var left = buffers.GetOutput(0);
        var peak = 0f;
        if (buffers.OutputChannelCount > 1)
        {
            var right = buffers.GetOutput(1);
            for (var i = 0; i < left.Length; i++)
            {
                left[i] = mix[i * 2];
                right[i] = mix[i * 2 + 1];
                peak = MathF.Max(peak, MathF.Max(MathF.Abs(left[i]), MathF.Abs(right[i])));
            }
        }
        else
        {
            for (var i = 0; i < left.Length; i++)
            {
                left[i] = 0.5f * (mix[i * 2] + mix[i * 2 + 1]);
                peak = MathF.Max(peak, MathF.Abs(left[i]));
            }
        }

        // A second of full-scale output is almost certainly a microphone feeding back.
        loudFrames = peak > 0.98f ? loudFrames + buffers.Frames : 0;
        if (loudFrames > buffers.SampleRate)
        {
            chain.Muted = true;
            feedbackDetected = true;
            loudFrames = 0;
        }
        meter.End(buffers.Frames, buffers.SampleRate);
    }
}
