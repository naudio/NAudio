using System;
using System.Collections.Immutable;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;
using NAudioSamples.Shared;

namespace NAudioDaw.Engine;

/// <summary>
/// An effect that is running, with the settings that can be changed. Once it is playing, only the
/// audio thread uses it. It can hold any <see cref="IAudioEffect"/>, and takes as long when it is
/// off as when it is on, so that switching it never moves the sound in time.
/// </summary>
internal sealed class EffectUnit : IAudioEffect
{
    /// <summary>
    /// Far too quiet to hear. Without it, filters and echoes die away to numbers so small that
    /// processors take much longer over them.
    /// </summary>
    public const float Floor = 1e-15f;

    private readonly IAudioEffect effect;
    private readonly Glide[] glides;
    private readonly bool isSend;
    private readonly ParameterSmoother mix = new();
    private readonly float[] dry = new float[Mixer.MaxFrames * 2];
    private float[] delayed = []; // the last few samples of input, as late as the effect's output
    private int delayedAt;
    private int sampleRate;
    private EffectSettings settings;

    /// <param name="effect">The effect to run.</param>
    /// <param name="glides">Settings that slide to a new value to avoid clicks.</param>
    /// <param name="parameters">What can be changed.</param>
    /// <param name="isSend">It is silent when it is off, instead of letting the sound through.</param>
    public EffectUnit(IAudioEffect effect, Glide[] glides, EffectParameter[] parameters, bool isSend = false)
    {
        this.effect = effect;
        this.glides = glides;
        this.isSend = isSend;
        Parameters = parameters;
        settings = new EffectSettings(true, [.. Array.ConvertAll(parameters, p => p.Value)]);
    }

    public EffectParameter[] Parameters { get; }

    /// <summary>A plug-in can change its own at any time, but this stays the same. See <see cref="WithNewLatency"/>.</summary>
    public int LatencySamples { get; private set; }

    /// <summary>How much a compressor, gate or limiter is turning the sound down, in dB.</summary>
    public float GainReductionDb => !settings.IsOn ? 0f : effect switch
    {
        CompressorEffect compressor => compressor.GainReductionDb,
        GateEffect gate => gate.GainReductionDb,
        LimiterEffect limiter => limiter.GainReductionDb,
        _ => 0f,
    };

    /// <summary>
    /// Gets ready to play with the settings that it was made with, which it makes room for. Then use
    /// <see cref="Start"/> for any others.
    /// </summary>
    public void Configure(WaveFormat format)
    {
        if (format.Channels != 2)
            throw new ArgumentException("The mix is in stereo.", nameof(format));
        sampleRate = format.SampleRate;
        effect.Configure(format);
        // Some make their buffers the first time that they are needed, which has to be before it plays.
        effect.Process(new float[dry.Length]);
        mix.Configure(sampleRate);
        SetLatency();
        Start(settings);
    }

    /// <summary>Makes another for the same effect, which has changed its latency, to take over from this one.</summary>
    public EffectUnit WithNewLatency()
    {
        var unit = new EffectUnit(effect, glides, Parameters, isSend) { sampleRate = sampleRate, settings = settings };
        unit.mix.Configure(sampleRate);
        unit.mix.Reset(settings.IsOn ? 1f : 0f);
        unit.SetLatency();
        return unit;
    }

    /// <summary>Tells a plug-in where it is on the timeline.</summary>
    public void SetTransport(long position, bool isPlaying, TimeGrid grid) => (effect as IPluginEffect)?.SetTransport(position, isPlaying, grid);

    /// <summary>Goes straight to some settings, before it has been heard.</summary>
    public void Start(EffectSettings first)
    {
        Apply(first);
        foreach (var glide in glides)
            glide.Configure(sampleRate);
        Reset();
    }

    /// <summary>Takes new settings. This doesn't allocate.</summary>
    public void Apply(EffectSettings latest)
    {
        if (latest == settings)
            return;
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (latest.Values[i] != settings.Values[i])
                Parameters[i].Value = latest.Values[i];
        }
        settings = latest;
    }

    public void Process(Span<float> buffer)
    {
        mix.SetTarget(settings.IsOn ? 1f : 0f);
        var input = dry.AsSpan(0, buffer.Length);
        buffer.CopyTo(input);
        DelayInput(input);
        foreach (ref var sample in buffer)
            sample += Floor;
        Glide.Process(effect, glides, buffer, 2);
        if (mix.IsSettled && mix.Target == 1f)
            return;
        // It keeps running while it is off, ready to be switched on again.
        for (var i = 0; i < buffer.Length; i += 2)
        {
            var amount = mix.Process();
            var rest = isSend ? 0f : 1f - amount;
            buffer[i] = buffer[i] * amount + input[i] * rest;
            buffer[i + 1] = buffer[i + 1] * amount + input[i + 1] * rest;
        }
    }

    public void Reset()
    {
        effect.Reset();
        mix.Reset(settings.IsOn ? 1f : 0f);
        Array.Clear(delayed);
        delayedAt = 0;
    }

    private void SetLatency()
    {
        LatencySamples = effect.LatencySamples;
        delayed = new float[LatencySamples * 2];
    }

    private void DelayInput(Span<float> input)
    {
        if (delayed.Length == 0)
            return;
        foreach (ref var sample in input)
        {
            (sample, delayed[delayedAt]) = (delayed[delayedAt], sample);
            delayedAt = delayedAt + 1 == delayed.Length ? 0 : delayedAt + 1;
        }
    }
}

/// <summary>The settings of a running effect, in the order of its parameters.</summary>
internal sealed record EffectSettings(bool IsOn, ImmutableArray<float> Values);
