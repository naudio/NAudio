using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>Plays through the default Windows output, and moves with it when headphones are plugged in.</summary>
/// <param name="source">What to play. It has to go on for ever.</param>
public sealed class WindowsOutput(ISampleProvider source) : IDisposable
{
    private const int LatencyMs = 100;

    /// <summary>How long it takes to play what it reads.</summary>
    public static TimeSpan Latency { get; } = TimeSpan.FromMilliseconds(LatencyMs);

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private WasapiPlayer? player;
    private bool isWanted;
    private bool isStarting;

    /// <summary>The output has failed. <see cref="StartAsync"/> can be tried again. It is raised on the window's thread.</summary>
    public event Action<Exception?>? Stopped;

    /// <summary>The rate that Windows is mixing at, so that audio is only converted once.</summary>
    public static int GetSampleRate()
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
        if (player != null || isStarting)
            return;
        isStarting = true;
        try
        {
            var opened = await new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithLatency(LatencyMs)
                .WithCategory(AudioStreamCategory.Media).BuildAsync();
            if (!isWanted)
            {
                opened.Dispose();
                return;
            }
            player = opened;
            player.PlaybackStopped += OnPlaybackStopped;
            player.Init(source.ToWaveProvider());
            player.Play();
        }
        catch
        {
            Stop();
            throw;
        }
        finally
        {
            isStarting = false;
        }
    }

    /// <summary>Closes the output, so that the computer can go to sleep.</summary>
    public void Stop()
    {
        isWanted = false;
        var old = player;
        player = null;
        old?.Dispose();
    }

    public void Dispose() => Stop();

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(sender, player))
            return;
        Stop();
        Stopped?.Invoke(e.Exception);
    });
}
