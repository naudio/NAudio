using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Dsp;

namespace NAudioDaw.Engine;

/// <summary>A project prepared for the audio thread, with its files open and decibels worked out. It never changes.</summary>
/// <param name="Tracks">In order.</param>
/// <param name="Latency">How late the sound comes out of the mixer, in frames, as some effects look ahead.</param>
/// <param name="MasterGain">Applied before the limiter.</param>
/// <param name="Master">The effects that the tracks share.</param>
/// <param name="Grid">The beats.</param>
/// <param name="MissingFiles">The files that couldn't be opened, and why.</param>
internal sealed record RenderPlan(TrackPlan[] Tracks, int Latency, float MasterGain, MasterPlan Master, TimeGrid Grid, IReadOnlyList<string> MissingFiles)
{
    public TrackPlan? FindTrack(Guid id) => Array.Find(Tracks, t => t.State.Id == id);

    public EffectPlan? FindEffect(Guid id) =>
        Tracks.SelectMany(t => t.Effects).Append(Master.Reverb).Append(Master.Delay).Append(Master.Limiter).FirstOrDefault(e => e.Id == id);

    /// <summary>The files that couldn't be opened, and any that have had a part that couldn't be read.</summary>
    public IReadOnlyList<string> FindProblems() =>
        [.. MissingFiles, .. Tracks.SelectMany(t => t.Clips).Select(c => c.Source.Problem).OfType<string>().Distinct()];
}

internal sealed record TrackPlan(TrackState State, float Left, float Right, float ReverbGain, float DelayGain, ClipPlan[] Clips, EffectPlan[] Effects, TrackChain Chain);

internal sealed record MasterPlan(MasterSection Section, double Tempo, EffectPlan Reverb, EffectPlan Delay, EffectPlan Limiter);

internal sealed record EffectPlan(Guid Id, EffectUnit Unit, EffectSettings Settings)
{
    /// <summary>Only the audio thread can do this.</summary>
    public void Apply() => Unit.Apply(Settings);
}

internal sealed record ClipPlan(AudioSource Source, long Start, long Offset, long Length, float Gain, long FadeIn, long FadeOut);

/// <summary>What the audio thread remembers about a track. It is handed on from one plan to the next.</summary>
internal sealed class TrackState
{
    public TrackState(Guid id, int sampleRate, float left, float right, float reverb, float delay, TrackChain chain)
    {
        Id = id;
        Chain = chain;
        Reverb.Configure(sampleRate);
        Delay.Configure(sampleRate);
        Left.Configure(sampleRate);
        Right.Configure(sampleRate);
        Monitor.Configure(sampleRate);
        Left.Reset(left);
        Right.Reset(right);
        Reverb.Reset(reverb);
        Delay.Reset(delay);
    }

    public Guid Id { get; }

    public ParameterSmoother Left { get; } = new();

    public ParameterSmoother Right { get; } = new();

    /// <summary>How much is sent to the reverb.</summary>
    public ParameterSmoother Reverb { get; } = new();

    public ParameterSmoother Delay { get; } = new();

    /// <summary>The level after everything else.</summary>
    public PeakMeter Meter { get; } = new();

    /// <summary>The effects that are running. While they aren't the plan's, the track is fading out so that they can change.</summary>
    public TrackChain Chain { get; set; }

    /// <summary>How far it has faded out for that, up to <see cref="Mixer.FadeFrames"/>.</summary>
    public int Dip { get; set; }

    /// <summary>How much of the input can be heard.</summary>
    public ParameterSmoother Monitor { get; } = new();
}

/// <summary>What to play, and from where.</summary>
internal readonly record struct Voice(RenderPlan? Plan, long Position, bool IsPlaying)
{
    public Voice Advance(int frames) => IsPlaying ? this with { Position = Position + frames } : this;
}
