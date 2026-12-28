using System;
using System.Threading;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// Holds one replaceable effect. A new effect is prepared on the calling thread; the
/// audio thread then fades the old one out, swaps, and fades back in, so changing amps
/// while playing doesn't click.
/// </summary>
public sealed class FadingSlot
{
    private readonly ParameterSmoother fade = new();
    private Content current = new(null, 1f);
    private Content? pending;
    private WaveFormat? format;

    /// <summary>
    /// Replaces the effect; null makes the slot a pass-through. <paramref name="gain"/> is
    /// applied after the effect. Call from the control thread.
    /// </summary>
    public void Load(IAudioEffect? effect, float gain = 1f)
    {
        if (effect != null && format != null)
            Prepare(effect, format);
        LoadPrepared(effect, gain);
    }

    /// <summary>
    /// Like <see cref="Load"/>, for an effect that is already prepared. It may share parts
    /// with the one playing now, as only the audio thread runs either of them.
    /// </summary>
    internal void LoadPrepared(IAudioEffect? effect, float gain = 1f) => Volatile.Write(ref pending, new Content(effect, gain));

    /// <summary>Prepares the slot for a format. Only call while no audio is running.</summary>
    public void Configure(WaveFormat waveFormat)
    {
        format = waveFormat;
        current = Interlocked.Exchange(ref pending, null) ?? current;
        if (current.Effect != null)
            Prepare(current.Effect, waveFormat);
        fade.Configure(waveFormat.SampleRate, 4f);
        fade.Reset(1f);
    }

    /// <summary>Processes a block on the audio thread.</summary>
    public void Process(Span<float> buffer)
    {
        if (Volatile.Read(ref pending) != null && fade.Current < 0.001f)
            current = Interlocked.Exchange(ref pending, null) ?? current;
        fade.SetTarget(Volatile.Read(ref pending) != null ? 0f : 1f);

        current.Effect?.Process(buffer);
        if (fade.IsSettled && fade.Target == 1f)
        {
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] *= current.Gain;
            return;
        }
        var channels = format?.Channels ?? 1;
        for (var i = 0; i + channels <= buffer.Length; i += channels)
        {
            var gain = current.Gain * fade.Process();
            for (var ch = 0; ch < channels; ch++)
                buffer[i + ch] *= gain;
        }
    }

    public void Reset() => current.Effect?.Reset();

    /// <summary>
    /// Configures the effect and runs a silent block, so that JIT compilation and buffer
    /// allocation happen here rather than on the audio thread.
    /// </summary>
    internal static void Prepare(IAudioEffect effect, WaveFormat waveFormat)
    {
        effect.Configure(waveFormat);
        effect.Process(new float[RigChain.BlockFrames * waveFormat.Channels]);
        effect.Reset();
    }

    private sealed record Content(IAudioEffect? Effect, float Gain);
}
