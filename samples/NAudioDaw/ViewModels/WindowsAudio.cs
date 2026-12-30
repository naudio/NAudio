using System;
using System.Collections.Generic;
using System.Windows.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;

namespace NAudioDaw.ViewModels;

/// <summary>Plays through the default Windows output. It can't record.</summary>
public sealed class WindowsAudio(ISampleProvider source) : IAudioDevice
{
    private const int LatencyMs = 50;

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private WasapiPlayer? player;

    public event Action? Interrupted
    {
        add { }
        remove { }
    }

    public event Action<Exception?>? Stopped;

    public IReadOnlyList<string> Inputs => [];

    public LiveAudio? Live => null;

    public int Latency => 0;

    public string Description => "The Windows output can play, but not record.";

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
