using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudioDaw.Engine;

namespace NAudioDaw.ViewModels;

/// <summary>Reads the waveforms of audio files in the background. Only the window's thread can use it.</summary>
public sealed class WaveformStore : IDisposable
{
    private readonly Dictionary<string, Task<WaveformPeaks>> waveforms = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim oneAtATime = new(1);
    private CancellationTokenSource stopping = new();

    /// <summary>Raised when another one is ready.</summary>
    public event Action? Changed;

    /// <summary>Finds a waveform, or starts to read it.</summary>
    /// <param name="path">The full path of a WAV file.</param>
    /// <param name="hasFailed">The file couldn't be read.</param>
    /// <returns>Null if it isn't ready.</returns>
    public WaveformPeaks? Find(string path, out bool hasFailed)
    {
        if (!waveforms.TryGetValue(path, out var waveform))
        {
            waveforms[path] = waveform = ReadAsync(path, stopping.Token);
            Announce(waveform);
        }
        hasFailed = waveform.IsFaulted;
        return waveform.IsCompletedSuccessfully ? waveform.Result : null;
    }

    /// <summary>Forgets them all, and closes any files that are being read.</summary>
    public async Task ClearAsync()
    {
        stopping.Cancel();
        await Task.WhenAll(waveforms.Values.Select(w => w.ContinueWith(_ => { }, TaskScheduler.Default)));
        waveforms.Clear();
        stopping.Dispose();
        stopping = new CancellationTokenSource();
    }

    /// <summary>Only after <see cref="ClearAsync"/>, in case one is still being read.</summary>
    public void Dispose()
    {
        stopping.Dispose();
        oneAtATime.Dispose();
    }

    private async void Announce(Task<WaveformPeaks> waveform)
    {
        await Task.WhenAny(waveform);
        Changed?.Invoke();
    }

    private async Task<WaveformPeaks> ReadAsync(string path, CancellationToken cancellation)
    {
        await oneAtATime.WaitAsync(cancellation);
        try
        {
            return await Task.Run(() => WaveformPeaks.Read(path, cancellation), cancellation);
        }
        finally
        {
            oneAtATime.Release();
        }
    }
}
