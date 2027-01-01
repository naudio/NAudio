using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NAudioSamples.Shared;

/// <summary>
/// Plays through any kind of output, and can change to another while it plays. Use it from the window's thread, which
/// ASIO drivers also need.
/// </summary>
/// <param name="source">What to play. It has to go on for ever, and is converted if the output needs another sample rate.</param>
/// <param name="settings">What to play through, until it is changed.</param>
public sealed class AudioOutput(ISampleProvider source, OutputSettings settings) : IDisposable
{
    private static readonly TimeSpan LongestStart = TimeSpan.FromSeconds(3);

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>Only one output is opened at a time.</summary>
    private readonly SemaphoreSlim gate = new(1);
    private Session? session;
    private bool isWanted;

    /// <summary>The output has failed. <see cref="StartAsync"/> can be tried again. It is raised on the window's thread.</summary>
    public event Action<Exception?>? Stopped;

    public OutputSettings Settings { get; private set; } = settings;

    public bool IsOpen => session != null;

    /// <summary>How long it takes to play what it reads.</summary>
    public TimeSpan Latency { get; private set; } = TimeSpan.FromMilliseconds(settings.DelayMs);

    /// <summary>The rate that Windows is mixing at, so that audio usually only has to be converted once.</summary>
    public static int GetDefaultSampleRate()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using var client = device.CreateAudioClient();
            return client.MixFormat.SampleRate;
        }
        catch (COMException)
        {
            // There is nothing to play through, but there could be later.
            return 48000;
        }
    }

    /// <summary>Opens the output, if it isn't already open.</summary>
    public async Task StartAsync()
    {
        isWanted = true;
        if (session != null)
            return;
        await gate.WaitAsync();
        try
        {
            if (session == null && isWanted)
                Use(await OpenAsync(Settings));
        }
        catch
        {
            Stop();
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Changes to another output, after opening it to see that it works. If it doesn't, this carries on with the last one
    /// and throws what went wrong.
    /// </summary>
    public async Task ChangeAsync(OutputSettings next)
    {
        await gate.WaitAsync();
        var wasOpen = session != null;
        try
        {
            // The old one has to go first, as it could be the same device.
            Stop();
            isWanted = true;
            var opened = await OpenAsync(next);
            Settings = next;
            Use(opened);
        }
        catch when (wasOpen)
        {
            try
            {
                if (isWanted)
                    Use(await OpenAsync(Settings));
            }
            catch (Exception ex)
            {
                Stop();
                Stopped?.Invoke(ex);
            }
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Closes the output, so that the computer can go to sleep.</summary>
    public void Stop()
    {
        isWanted = false;
        var old = session;
        session = null;
        old?.Dispose();
    }

    /// <summary>Opens the window that ASIO drivers have for their settings. The driver has to be playing.</summary>
    public void ShowDriverSettings() => session?.ShowDriverSettings?.Invoke();

    public void Dispose() => Stop();

    /// <summary>Says what went wrong, without the codes that Windows uses.</summary>
    public static string Explain(Exception exception) => (uint)exception.HResult switch
    {
        0x88890004 => "The device was disconnected, or its settings changed.",
        0x88890008 => "The device can't play this format.",
        0x8889000A => "Another app has the device to itself.",
        0x8889000E => "Windows is set not to let apps have this device to themselves.",
        0x80070490 => "The device isn't there any more.",
        _ => exception.Message,
    };

    private void Use(Session opened)
    {
        // It could have been stopped while it was opening.
        if (!isWanted)
        {
            opened.Dispose();
            return;
        }
        session = opened;
        Latency = opened.Latency;
    }

    private async Task<Session> OpenAsync(OutputSettings wanted)
    {
        var opening = new Session(source);
        opening.Failed += ex => dispatcher.BeginInvoke(() => OnFailed(opening, ex));
        try
        {
            switch (wanted.Kind)
            {
                case OutputKind.Asio:
                    OpenAsio(opening, wanted);
                    break;
                case OutputKind.WaveOut:
                    // It has two buffers, and the sound waits for both of them.
                    var waveOut = new WaveOut { DeviceNumber = OutputDevices.FindWaveOut(wanted.Device), NumberOfBuffers = 2, BufferMilliseconds = wanted.DelayMs / 2 };
                    opening.Play(waveOut, TimeSpan.FromMilliseconds(wanted.DelayMs));
                    break;
                case OutputKind.DirectSound:
                    var directSound = new DirectSoundOut(wanted.Device == null ? Guid.Empty : Guid.Parse(wanted.Device), wanted.DelayMs / 2);
                    opening.Play(directSound, TimeSpan.FromMilliseconds(wanted.DelayMs));
                    break;
                default:
                    await OpenWasapiAsync(opening, wanted);
                    break;
            }
            // Some only find out that they can't play once they have started.
            await opening.Started.WaitAsync(LongestStart);
            return opening;
        }
        catch (TimeoutException)
        {
            opening.Dispose();
            throw new InvalidOperationException("The device opened, but it isn't playing anything.");
        }
        catch
        {
            opening.Dispose();
            throw;
        }
    }

    private static async Task OpenWasapiAsync(Session opening, OutputSettings wanted)
    {
        var builder = new WasapiPlayerBuilder().WithLatency(wanted.DelayMs).WithCategory(AudioStreamCategory.Media);
        var isExclusive = wanted.Kind == OutputKind.WasapiExclusive;
        if (isExclusive)
            builder.WithExclusiveMode();
        if (wanted.Device != null)
        {
            using var devices = new MMDeviceEnumerator();
            builder.WithDevice(devices.GetDevice(wanted.Device));
        }
        else if (!isExclusive)
        {
            // This moves along with the default device, such as when headphones are plugged in.
            builder.WithDefaultDeviceStreamRouting();
        }
        var player = await builder.BuildAsync();
        opening.Own(player);
        var rate = opening.SourceFormat.SampleRate;
        if (isExclusive)
        {
            // Windows doesn't convert anything in this mode, so ask what the device can do.
            rate = player.GetSupportedExclusiveFormat(new WaveFormat(rate, 24, 2))?.SampleRate
                ?? throw new NotSupportedException("The device has no format that this can play.");
        }
        opening.Play(player, TimeSpan.FromMilliseconds(wanted.DelayMs), rate);
    }

    private void OpenAsio(Session opening, OutputSettings wanted)
    {
        var name = wanted.Device ?? throw new InvalidOperationException("No ASIO driver has been chosen.");
        AsioDevice device;
        try
        {
            device = AsioDevice.Open(name);
        }
        catch (Exception ex)
        {
            // ASIO lists every driver, whether or not its hardware is there, and most don't say what is wrong.
            throw new InvalidOperationException($"{name} would not open. Check that it is connected, switched on and not in use by another app.", ex);
        }
        opening.Own(device);
        if (device.Capabilities.NbOutputChannels < 2)
            throw new NotSupportedException($"{name} doesn't have two outputs.");
        var rate = opening.SourceFormat.SampleRate;
        if (!device.IsSampleRateSupported(rate))
            rate = device.CurrentSampleRate;
        device.Stopped += (_, e) =>
        {
            if (e.Exception != null)
                opening.Fail(e.Exception);
        };
        device.DriverResetRequest += (_, _) => dispatcher.BeginInvoke(() => ReopenAsync(opening));
        device.InitPlayback(new AsioPlaybackOptions { Source = opening.Connect(rate).ToWaveProvider(), AutoStopOnEndOfStream = false });
        device.Start();
        opening.Latency = TimeSpan.FromSeconds((double)device.OutputLatencySamples / rate);
        opening.ShowDriverSettings = device.ShowControlPanel;
    }

    /// <summary>Something was changed in the driver's own settings.</summary>
    private async void ReopenAsync(Session changed)
    {
        if (session != changed)
            return;
        try
        {
            await ChangeAsync(Settings);
        }
        catch (Exception)
        {
            // It has been tried twice by now, and anything that is listening has been told.
        }
    }

    private void OnFailed(Session failed, Exception? problem)
    {
        if (session != failed)
            return;
        Stop();
        Stopped?.Invoke(problem);
    }

    /// <summary>One opening of an output.</summary>
    private sealed class Session(ISampleProvider source) : ISampleProvider, IDisposable
    {
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IDisposable? device;
        private volatile bool isClosed;

        /// <summary>It stopped by itself. It is raised on any thread.</summary>
        public event Action<Exception?>? Failed;

        /// <summary>Finishes when the output first asks for something to play.</summary>
        public Task Started => started.Task;

        public TimeSpan Latency { get; set; }

        public Action? ShowDriverSettings { get; set; }

        public WaveFormat SourceFormat => source.WaveFormat;

        WaveFormat ISampleProvider.WaveFormat => source.WaveFormat;

        /// <summary>Closes a device when this closes.</summary>
        public void Own(IDisposable opened) => device = opened;

        public void Play(IWavePlayer player, TimeSpan latency, int? rate = null)
        {
            Own(player);
            Latency = latency;
            player.PlaybackStopped += (_, e) => Fail(e.Exception);
            player.Init(Connect(rate ?? SourceFormat.SampleRate).ToWaveProvider());
            player.Play();
        }

        public ISampleProvider Connect(int rate) => rate == SourceFormat.SampleRate ? this : new WdlResamplingSampleProvider(this, rate);

        public void Fail(Exception? problem)
        {
            if (isClosed)
                return;
            started.TrySetException(problem ?? new InvalidOperationException("The device stopped by itself."));
            Failed?.Invoke(problem);
        }

        int ISampleProvider.Read(Span<float> buffer)
        {
            // Some outputs ask for a little more after they are closed, which by now belongs to the next one.
            if (isClosed)
            {
                buffer.Clear();
                return buffer.Length;
            }
            started.TrySetResult();
            return source.Read(buffer);
        }

        public void Dispose()
        {
            isClosed = true;
            // Nobody could be waiting for it.
            _ = started.Task.Exception;
            device?.Dispose();
        }
    }
}
