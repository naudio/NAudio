using System;
using System.Windows.Threading;
using NAudio.Wave;

namespace NAudioDaw.ViewModels;

/// <summary>Plays through the default output, which is opened the first time that it's needed.</summary>
public sealed class AudioOutput(ISampleProvider source) : IDisposable
{
    private const int LatencyMs = 50;

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private WasapiPlayer? player;

    /// <summary>Raised if the device is unplugged. The next <see cref="Start"/> opens the new default.</summary>
    public event Action<Exception?>? Stopped;

    public void Start()
    {
        if (player != null)
            return;
        try
        {
            player = new WasapiPlayerBuilder().WithLatency(LatencyMs).WithMmcssThreadPriority("Pro Audio").Build();
            player.PlaybackStopped += OnPlaybackStopped;
            player.Init(source.ToWaveProvider());
            player.Play();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        var old = player;
        player = null;
        old?.Dispose();
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(sender, player))
            return;
        Dispose();
        Stopped?.Invoke(e.Exception);
    });
}
