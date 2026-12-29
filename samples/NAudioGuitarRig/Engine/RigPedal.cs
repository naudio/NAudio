using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudio.Wave;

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

    public void Process(Span<float> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var moving = false;
            foreach (var glide in glides)
                moving |= glide.Step();
            var samples = moving ? Math.Min(buffer.Length, channels) : buffer.Length;
            Effect.Process(buffer[..samples]);
            buffer = buffer[samples..];
        }
    }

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

/// <summary>A setting that slides to its new value instead of jumping.</summary>
internal sealed class Glide
{
    private readonly Action<float> apply;
    private readonly double milliseconds;
    private double current; // in float, the last small steps would round to nothing
    private double amount = 1;

    /// <param name="value">The starting value.</param>
    /// <param name="milliseconds">The time taken to cover most of the distance.</param>
    /// <param name="apply">Passes each value on to the effect.</param>
    public Glide(float value, double milliseconds, Action<float> apply)
    {
        this.apply = apply;
        this.milliseconds = milliseconds;
        current = Target = value;
        apply(value);
    }

    /// <summary>Where the setting is heading, which is what the knob shows.</summary>
    public float Target { get; set; }

    /// <summary>Jumps to the target, ready to start.</summary>
    public void Configure(double stepsPerSecond)
    {
        amount = 1 - Math.Exp(-1000 / (milliseconds * stepsPerSecond));
        current = Target;
        apply(Target);
    }

    /// <summary>Moves one step; false if there was nowhere to go.</summary>
    public bool Step()
    {
        if (current == Target)
            return false;
        current += amount * (Target - current);
        if (Math.Abs(Target - current) <= 1e-5 * (1 + Math.Abs(Target)))
            current = Target;
        apply((float)current);
        return true;
    }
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
