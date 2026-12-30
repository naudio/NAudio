using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudio.Wave;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// An effect dressed as a pedal: a name and a few knobs, each mapped onto the effect's
/// own properties. A pedal works in mono before the amp or in stereo after it, because
/// the effect takes its channel count from the format it is configured with.
/// </summary>
/// <remarks>
/// Many effects jump straight to a new setting, which is heard as a click. So knobs can
/// be given a <see cref="Glide"/>, and while one is moving the pedal works a sample at a time.
/// </remarks>
public sealed class RigPedal : IParameterized, IAudioEffect
{
    private readonly Glide[] glides;
    private int channels = 1;

    public RigPedal(string name, AudioEffect effect, params EffectParameter[] parameters)
    {
        Name = name;
        Effect = effect;
        Parameters = parameters;
        glides = [];
    }

    internal RigPedal(string name, AudioEffect effect, Glide[] glides, params EffectParameter[] parameters)
        : this(name, effect, parameters)
    {
        this.glides = glides;
    }

    public string Name { get; }

    public AudioEffect Effect { get; }

    public IReadOnlyList<EffectParameter> Parameters { get; }

    public bool IsOn
    {
        get => !Effect.Bypass;
        set => Effect.Bypass = !value;
    }

    public int LatencySamples => Effect.LatencySamples;

    public void Configure(WaveFormat format)
    {
        channels = format.Channels;
        foreach (var glide in glides)
            glide.Configure(format.SampleRate);
        Effect.Configure(format);
    }

    public void Process(Span<float> buffer) => Glide.Process(Effect, glides, buffer, channels);

    public void Reset() => Effect.Reset();

    /// <summary>
    /// Moves the knobs and footswitch to saved positions. Knobs that weren't saved go back
    /// to their defaults.
    /// </summary>
    public void SetState(PedalState state)
    {
        IsOn = state.IsOn;
        foreach (var knob in Parameters)
        {
            knob.Value = state.Knobs?.TryGetValue(knob.Name, out var value) == true
                ? Math.Clamp(value, knob.Minimum, knob.Maximum)
                : knob.DefaultValue;
        }
    }

    /// <summary>The knob positions and footswitch, from which <see cref="PedalCatalog.Create(PedalState)"/> makes a copy.</summary>
    public PedalState GetState() => new(Name, IsOn, Parameters.ToDictionary(p => p.Name, p => p.Value));
}

/// <summary>
/// Pedals wired one after another. A row never changes: moving a pedal makes a new row
/// holding the same pedals, which <see cref="FadingSlot"/> can swap in while playing.
/// </summary>
internal sealed class PedalRow : IAudioEffect
{
    private readonly RigPedal[] pedals;

    public PedalRow(IEnumerable<RigPedal> pedals)
    {
        this.pedals = [.. pedals];
    }

    public IReadOnlyList<RigPedal> Pedals => pedals;

    public int LatencySamples => 0;

    public void Configure(WaveFormat format)
    {
        foreach (var pedal in pedals)
            pedal.Configure(format);
    }

    public void Process(Span<float> buffer)
    {
        foreach (var pedal in pedals)
            pedal.Process(buffer);
    }

    public void Reset()
    {
        foreach (var pedal in pedals)
            pedal.Reset();
    }
}
