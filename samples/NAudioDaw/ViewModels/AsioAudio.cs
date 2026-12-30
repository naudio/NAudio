using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;

namespace NAudioDaw.ViewModels;

/// <summary>
/// Plays through the first two outputs of an ASIO device, and records from any of its inputs. They
/// are all open the whole time, so that tracks can be armed without interrupting the sound.
/// </summary>
public sealed class AsioAudio(ProjectPlayer player, string driverName) : IAudioDevice
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private AsioDevice? device;
    private float[] stereo = [];

    public event Action? Interrupted;

    public event Action<Exception?>? Stopped;

    public IReadOnlyList<string> Inputs { get; private set; } = [];

    public LiveAudio? Live { get; private set; }

    public int Latency => device == null ? 0 : device.InputLatencySamples + device.OutputLatencySamples;

    public string Description => device == null
        ? $"{driverName} opens when you play, arm a track or listen to an input."
        : $"Buffer {device.FramesPerBuffer} samples, latency {1000.0 * Latency / player.WaveFormat.SampleRate:0.0} ms";

    public void Start()
    {
        if (device != null)
            return;
        try
        {
            device = Open();
            var opened = device;
            var rate = player.WaveFormat.SampleRate;
            if (!device.IsSampleRateSupported(rate))
                throw new InvalidOperationException($"{driverName} can't run at this project's sample rate, {rate / 1000.0:0.#} kHz.");
            var capabilities = device.Capabilities;
            device.InitDuplex(new AsioDuplexOptions
            {
                InputChannels = [.. Enumerable.Range(0, capabilities.NbInputChannels)],
                OutputChannels = capabilities.NbOutputChannels > 1 ? [0, 1] : [0],
                SampleRate = rate,
                Processor = OnBuffer,
            });
            Inputs = [.. capabilities.InputChannelInfos.Take(capabilities.NbInputChannels).Select(c => c.name)];
            device.DriverResetRequest += (_, _) => dispatcher.BeginInvoke(() => Restart(opened));
            device.Stopped += (_, e) => dispatcher.BeginInvoke(() =>
            {
                if (e.Exception != null && device == opened)
                    Fail(e.Exception);
            });
            Run(device);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void ShowControlPanel() => device?.ShowControlPanel();

    public void Dispose()
    {
        var old = device;
        device = null;
        old?.Dispose(); // stops the driver first
        Live = null;
    }

    /// <summary>
    /// ASIO lists every installed driver whether or not its hardware is there, and most report any
    /// problem by just refusing to start. So the message covers the likely causes.
    /// </summary>
    private AsioDevice Open()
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

    /// <summary>The user has changed something in the driver's control panel.</summary>
    private void Restart(AsioDevice changed)
    {
        if (device != changed)
            return;
        Interrupted?.Invoke();
        try
        {
            changed.Stop();
            changed.Reinitialize();
            Run(changed);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private void Run(AsioDevice asio)
    {
        var routes = Live?.Routes ?? [];
        Live = new LiveAudio(player, asio.Capabilities.NbInputChannels, asio.FramesPerBuffer) { Routes = routes };
        stereo = new float[asio.FramesPerBuffer * 2];
        asio.Start();
    }

    private void Fail(Exception problem)
    {
        Dispose();
        Stopped?.Invoke(problem);
    }

    private void OnBuffer(in AsioProcessBuffers buffers)
    {
        if (Live is not { } live)
            return;
        for (var i = 0; i < live.Inputs.Length; i++)
            buffers.GetInput(i).CopyTo(live.Inputs[i]);
        var mix = stereo.AsSpan(0, buffers.Frames * 2);
        live.Process(mix);
        var left = buffers.GetOutput(0);
        var right = buffers.OutputChannelCount > 1 ? buffers.GetOutput(1) : [];
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = right.IsEmpty ? 0.5f * (mix[i * 2] + mix[i * 2 + 1]) : mix[i * 2];
            if (!right.IsEmpty)
                right[i] = mix[i * 2 + 1];
        }
    }
}
