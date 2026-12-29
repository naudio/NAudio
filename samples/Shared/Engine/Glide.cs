using System;
using NAudio.Effects;

namespace NAudioSamples.Shared;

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

    /// <summary>Runs an effect, a sample at a time while any of its settings are moving.</summary>
    public static void Process(IAudioEffect effect, Glide[] glides, Span<float> buffer, int channels)
    {
        while (!buffer.IsEmpty)
        {
            var moving = false;
            foreach (var glide in glides)
                moving |= glide.Step();
            var samples = moving ? Math.Min(buffer.Length, channels) : buffer.Length;
            effect.Process(buffer[..samples]);
            buffer = buffer[samples..];
        }
    }
}
