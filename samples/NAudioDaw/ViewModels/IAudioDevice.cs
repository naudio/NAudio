using System;
using System.Collections.Generic;
using NAudioDaw.Engine;

namespace NAudioDaw.ViewModels;

/// <summary>Somewhere to play the project, and perhaps to record from. The events are raised on the window's thread.</summary>
public interface IAudioDevice : IDisposable
{
    /// <summary>The device is about to pause while its settings change, so any recording has to end.</summary>
    event Action? Interrupted;

    /// <summary>The device has failed or been unplugged. <see cref="Start"/> can be tried again.</summary>
    event Action<Exception?>? Stopped;

    /// <summary>The names of the inputs. There are none until it has started, or if it can't record.</summary>
    IReadOnlyList<string> Inputs { get; }

    /// <summary>Null until it has started, or if it can't record.</summary>
    LiveAudio? Live { get; }

    /// <summary>How late a recording arrives, compared with what it was played along to, in frames.</summary>
    int Latency { get; }

    /// <summary>What it is doing, for the user.</summary>
    string Description { get; }

    /// <summary>Opens the device, if it isn't already open.</summary>
    void Start();
}
