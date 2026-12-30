using System;
using System.Threading;
using NAudio.Vst3;
using NAudio.Wave;
using NAudioDaw.Engine;

namespace NAudioDaw.Plugins;

/// <summary>Runs a VST 3 plug-in as one of the mixer's effects, which are all in stereo.</summary>
internal sealed class VstEffect : IPluginEffect
{
    /// <summary>Audio that hasn't asked for anything for this long has stopped.</summary>
    private const int IdleMilliseconds = 200;

    private readonly Vst3Plugin plugin;
    private readonly Lock gate = new(); // held while the plug-in is processing, or can't be
    private readonly float[] input;
    private readonly float[] output;
    private readonly float fadeStep;
    private Vst3MusicalContext context;
    private float level = 1f;
    private long lastProcessed;
    private volatile bool isHeld;
    private volatile bool isSilent;
    private volatile string? problem;

    /// <param name="plugin">This disposes it.</param>
    public VstEffect(Vst3Plugin plugin)
    {
        this.plugin = plugin;
        input = new float[plugin.MaxBlockSize * plugin.InputChannelCount];
        output = new float[plugin.MaxBlockSize * plugin.OutputChannelCount];
        fadeStep = 200f / plugin.SampleRate;
        plugin.StateChanged += (_, _) => Changed?.Invoke();
        plugin.LatencyChanged += (_, _) => LatencyChanged?.Invoke();
    }

    public event Action? Changed;

    public event Action? LatencyChanged;

    public int LatencySamples => (int)plugin.LatencySamples;

    public string? Problem => problem;

    /// <summary>Makes the plug-in's own window, or null if it doesn't have one. Dispose it before this.</summary>
    public Vst3PluginView? CreateView() => plugin.CreateView();

    public void Configure(WaveFormat format)
    {
        if (format.SampleRate != plugin.SampleRate || format.Channels != 2)
            throw new ArgumentException("The plug-in was made for a different format.", nameof(format));
    }

    public void SetTransport(long position, bool isPlaying, TimeGrid grid)
    {
        // Plug-ins count in quarter notes, which are this app's beats.
        var beat = position / grid.FramesPerBeat;
        context = new Vst3MusicalContext(isPlaying, position, beat, Math.Floor(beat / grid.BeatsPerBar) * grid.BeatsPerBar, grid.Tempo, grid.BeatsPerBar, 4);
    }

    public void Process(Span<float> buffer)
    {
        Volatile.Write(ref lastProcessed, Environment.TickCount64);
        if (problem != null)
            return;
        if (!gate.TryEnter())
        {
            // It is being given its settings. The audio thread never waits.
            level = 0f;
            buffer.Clear();
            return;
        }
        try
        {
            if (isHeld && level == 0f)
            {
                isSilent = true;
                buffer.Clear();
                return;
            }
            for (var rest = buffer; !rest.IsEmpty;)
            {
                var part = rest[..Math.Min(rest.Length, plugin.MaxBlockSize * 2)];
                Run(part);
                rest = rest[part.Length..];
            }
            Fade(buffer);
        }
        catch (Exception ex)
        {
            // An exception here would stop everything else too.
            problem = ex.Message;
        }
        finally
        {
            gate.Exit();
        }
    }

    /// <summary>It is left ringing, as the only way to clear a plug-in isn't safe on the audio thread.</summary>
    public void Reset()
    {
    }

    public string Save()
    {
        // Some only take in what was changed in their window as they process.
        if (Environment.TickCount64 - Volatile.Read(ref lastProcessed) > IdleMilliseconds && problem == null)
        {
            lock (gate)
                Run(new float[plugin.MaxBlockSize * 2]);
        }
        return Convert.ToBase64String(plugin.SaveState());
    }

    public void Load(string state)
    {
        var bytes = Convert.FromBase64String(state);
        // It can't be processing at the same time, so this fades it out first.
        isSilent = false;
        isHeld = true;
        while (!isSilent && Environment.TickCount64 - Volatile.Read(ref lastProcessed) < IdleMilliseconds)
            Thread.Sleep(1);
        try
        {
            lock (gate)
                plugin.LoadState(bytes);
        }
        finally
        {
            isHeld = false;
        }
    }

    public void Dispose() => plugin.Dispose();

    private void Run(Span<float> buffer)
    {
        var frames = buffer.Length / 2;
        if (plugin.InputChannelCount == 2)
        {
            buffer.CopyTo(input);
        }
        else
        {
            for (var i = 0; i < frames; i++)
                input[i] = 0.5f * (buffer[i * 2] + buffer[i * 2 + 1]);
        }
        plugin.SetMusicalContext(context);
        plugin.Process(input.AsSpan(0, frames * plugin.InputChannelCount), output, frames);
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = output[plugin.OutputChannelCount == 2 ? i : i / 2];
    }

    private void Fade(Span<float> buffer)
    {
        var target = isHeld ? 0f : 1f;
        if (level == target)
            return;
        for (var i = 0; i < buffer.Length; i += 2)
        {
            level = target > level ? Math.Min(1f, level + fadeStep) : Math.Max(0f, level - fadeStep);
            buffer[i] *= level;
            buffer[i + 1] *= level;
        }
    }
}
