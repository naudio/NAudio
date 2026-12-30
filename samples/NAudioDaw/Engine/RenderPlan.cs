using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Dsp;

namespace NAudioDaw.Engine;

/// <summary>A project prepared for the audio thread, with its files open and decibels worked out. It never changes.</summary>
internal sealed record RenderPlan(TrackPlan[] Tracks, float MasterGain, TimeGrid Grid, IReadOnlyList<string> MissingFiles)
{
    /// <summary>The files that couldn't be opened, and any that have had a part that couldn't be read.</summary>
    public IReadOnlyList<string> FindProblems() =>
        [.. MissingFiles, .. Tracks.SelectMany(t => t.Clips).Select(c => c.Source.Problem).OfType<string>().Distinct()];
}

internal sealed record TrackPlan(TrackState State, float Left, float Right, ClipPlan[] Clips);

internal sealed record ClipPlan(AudioSource Source, long Start, long Offset, long Length, float Gain, long FadeIn, long FadeOut);

/// <summary>What the audio thread remembers about a track. It is handed on from one plan to the next.</summary>
internal sealed class TrackState
{
    public TrackState(Guid id, int sampleRate, float left, float right)
    {
        Id = id;
        Left.Configure(sampleRate);
        Right.Configure(sampleRate);
        Monitor.Configure(sampleRate);
        Left.Reset(left);
        Right.Reset(right);
    }

    public Guid Id { get; }

    public ParameterSmoother Left { get; } = new();

    public ParameterSmoother Right { get; } = new();

    /// <summary>How much of the input can be heard.</summary>
    public ParameterSmoother Monitor { get; } = new();
}

/// <summary>What to play, and from where.</summary>
internal readonly record struct Voice(RenderPlan? Plan, long Position, bool IsPlaying)
{
    public Voice Advance(int frames) => IsPlaying ? this with { Position = Position + frames } : this;
}
