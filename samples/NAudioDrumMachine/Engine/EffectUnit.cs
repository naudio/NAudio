using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudio.Wave;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.Engine;

/// <summary>The saved settings of an <see cref="EffectUnit"/>.</summary>
public sealed record EffectState(bool IsOn, IReadOnlyDictionary<string, float> Settings);

/// <summary>An effect with a name, a switch and a few controls, some of which slide to new values to avoid clicks.</summary>
public sealed class EffectUnit : IAudioEffect
{
    private readonly AudioEffect effect;
    private readonly Glide[] glides;
    private readonly GainEffect? output;
    private int channels;

    /// <param name="name">What to call it.</param>
    /// <param name="effect">The effect to run.</param>
    /// <param name="glides">Settings that slide.</param>
    /// <param name="output">A level control to put after the effect, if it needs one.</param>
    /// <param name="parameters">The controls to show.</param>
    internal EffectUnit(string name, AudioEffect effect, Glide[] glides, GainEffect? output, params EffectParameter[] parameters)
    {
        Name = name;
        this.effect = effect;
        this.glides = glides;
        this.output = output;
        Parameters = parameters;
    }

    public string Name { get; }

    public IReadOnlyList<EffectParameter> Parameters { get; }

    public bool IsOn
    {
        get => !effect.Bypass;
        set => effect.Bypass = !value;
    }

    public bool IsCompressor => effect is CompressorEffect;

    /// <summary>How much a compressor is turning the sound down, in dB. 0 for other effects.</summary>
    public float GainReductionDb => IsOn && effect is CompressorEffect compressor ? compressor.GainReductionDb : 0f;

    public int LatencySamples => effect.LatencySamples;

    public void Configure(WaveFormat format)
    {
        channels = format.Channels;
        foreach (var glide in glides)
            glide.Configure(format.SampleRate);
        effect.Configure(format);
        output?.Configure(format);
    }

    public void Process(Span<float> buffer)
    {
        Glide.Process(effect, glides, buffer, channels);
        output?.Process(buffer);
    }

    public void Reset()
    {
        effect.Reset();
        output?.Reset();
    }

    public EffectState GetState() => new(IsOn, Parameters.ToDictionary(p => p.Name, p => p.Value));

    /// <summary>Goes to saved settings. Any that weren't saved stay as they are.</summary>
    public void SetState(EffectState state)
    {
        IsOn = state.IsOn;
        foreach (var parameter in Parameters)
        {
            if (state.Settings.TryGetValue(parameter.Name, out var value))
                parameter.Value = Math.Clamp(value, parameter.Minimum, parameter.Maximum);
        }
    }
}
