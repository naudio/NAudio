using System;
using NAudio.Dsp;

namespace NAudioDaw.Engine;

/// <summary>
/// Mixes a project in stereo. Playing and exporting both use this, so they sound the same. It only
/// uses what is already in memory, and doesn't allocate.
/// </summary>
internal sealed class Mixer
{
    public const int MaxFrames = 1024;

    private readonly float[] trackMix = new float[MaxFrames * 2];
    private readonly float[] clipMix = new float[MaxFrames * 2];
    private readonly float[] weights = new float[MaxFrames];
    private readonly ParameterSmoother master = new();
    private RenderPlan? applied;

    public Mixer(int sampleRate)
    {
        FadeFrames = sampleRate / 200;
        master.Configure(sampleRate);
    }

    /// <summary>How long it takes to fade from one voice to the next.</summary>
    public int FadeFrames { get; }

    /// <summary>
    /// Mixes the next few frames of a voice, which come out <see cref="RenderPlan.Latency"/> later. For the first <see cref="FadeFrames"/> after a change it is
    /// given the old voice too, and fades between them so that the change doesn't click. Each track is
    /// faded separately, before its effects.
    /// </summary>
    /// <param name="output">Stereo, for up to <see cref="MaxFrames"/>.</param>
    /// <param name="next">What to play.</param>
    /// <param name="old">What was playing before.</param>
    /// <param name="faded">The number of frames since the change.</param>
    /// <param name="live">Has the inputs of any tracks that are being monitored.</param>
    /// <param name="liveOffset">Where these frames start in the inputs.</param>
    /// <returns>False if some of the audio wasn't in memory. That part is silent.</returns>
    public bool Render(Span<float> output, in Voice next, in Voice old, int faded, LiveAudio? live = null, int liveOffset = 0)
    {
        output.Clear();
        if (next.Plan == null)
            return true;
        var frames = output.Length / 2;
        var isFading = faded < FadeFrames;
        if (isFading)
        {
            for (var i = 0; i < frames; i++)
            {
                var x = Math.Min(1f, (faded + i) / (float)FadeFrames);
                weights[i] = x * x * (3f - 2f * x);
            }
        }

        if (applied != next.Plan)
            Apply(next.Plan);
        var section = next.Plan.Master.Section;
        var sends = section.Prepare(frames);
        var complete = true;
        foreach (var track in next.Plan.Tracks)
        {
            var mix = trackMix.AsSpan(0, output.Length);
            mix.Clear();
            var before = isFading ? Find(old.Plan, track.State) : null;
            if (!isFading || (before?.Clips == track.Clips && old.IsPlaying == next.IsPlaying && old.Position == next.Position))
            {
                complete &= MixClips(mix, track, next);
            }
            else
            {
                complete &= AddFaded(mix, track, next, true);
                if (before != null)
                    complete &= AddFaded(mix, before, old, false);
            }
            live?.AddMonitor(mix, track.State, liveOffset);
            RunEffects(mix, track, next);
            AddToOutput(output, mix, track, ref sends);
        }
        if (isFading && old.Plan != null && old.Plan != next.Plan)
        {
            // Tracks that have been removed.
            foreach (var track in old.Plan.Tracks)
            {
                if (Find(next.Plan, track.State) != null)
                    continue;
                var mix = trackMix.AsSpan(0, output.Length);
                mix.Clear();
                complete &= MixClips(mix, track, old);
                RunEffects(mix, track, old);
                for (var i = 0; i < mix.Length; i++)
                    mix[i] *= 1f - weights[i / 2];
                AddToOutput(output, mix, track, ref sends);
            }
        }

        section.Return(output, sends);
        master.SetTarget(next.Plan.MasterGain);
        for (var i = 0; i < output.Length; i += 2)
        {
            var gain = master.Process();
            output[i] *= gain;
            output[i + 1] *= gain;
        }
        section.Finish(output);
        return complete;
    }

    /// <summary>Passes on the settings of the effects. They all slide or fade to new ones.</summary>
    private void Apply(RenderPlan plan)
    {
        foreach (var track in plan.Tracks)
        {
            foreach (var effect in track.Effects)
                effect.Apply();
        }
        plan.Master.Section.Apply(plan.Master);
        if (applied == null)
            master.Reset(plan.MasterGain);
        applied = plan;
    }

    /// <summary>
    /// Puts a track through its effects. If some have been added, moved or removed, or the track has to
    /// wait longer for the others, it dips to silence for a few milliseconds while that changes. What
    /// comes out of the old effects fades away, and then what goes into the new ones fades in. That way
    /// nothing in them starts or ends suddenly, however long they hold on to it.
    /// </summary>
    private void RunEffects(Span<float> mix, TrackPlan track, in Voice voice)
    {
        var state = track.State;
        var done = 0;
        while (!mix.IsEmpty)
        {
            if (state.Chain != track.Chain && state.Dip == FadeFrames)
            {
                state.Chain = track.Chain;
                state.Chain.Reset();
            }
            var isLeaving = state.Chain != track.Chain;
            var part = isLeaving ? mix[..(Math.Min(mix.Length / 2, FadeFrames - state.Dip) * 2)] : mix;
            if (!isLeaving && state.Dip > 0)
                Dip(part, state, -1);
            state.Chain.Process(part, voice, done);
            done += part.Length / 2;
            if (isLeaving)
                Dip(part, state, 1);
            mix = mix[part.Length..];
        }
    }

    private void Dip(Span<float> mix, TrackState state, int by)
    {
        for (var i = 0; i < mix.Length; i += 2)
        {
            state.Dip = Math.Clamp(state.Dip + by, 0, FadeFrames);
            var x = 1f - state.Dip / (float)FadeFrames;
            var gain = x * x * (3f - 2f * x);
            mix[i] *= gain;
            mix[i + 1] *= gain;
        }
    }

    private static TrackPlan? Find(RenderPlan? plan, TrackState state)
    {
        if (plan == null)
            return null;
        foreach (var track in plan.Tracks)
        {
            if (track.State == state)
                return track;
        }
        return null;
    }

    private static void AddToOutput(Span<float> output, Span<float> mix, TrackPlan track, ref Sends sends)
    {
        var (left, right) = (track.State.Left, track.State.Right);
        left.SetTarget(track.Left);
        right.SetTarget(track.Right);
        var peak = 0f;
        for (var i = 0; i < output.Length; i += 2)
        {
            mix[i] *= left.Process();
            mix[i + 1] *= right.Process();
            output[i] += mix[i];
            output[i + 1] += mix[i + 1];
            peak = MathF.Max(peak, MathF.Max(MathF.Abs(mix[i]), MathF.Abs(mix[i + 1])));
        }
        track.State.Meter.Add(peak);
        sends.HasReverb |= Send(sends.Reverb, mix, track.State.Reverb, track.ReverbGain);
        sends.HasDelay |= Send(sends.Delay, mix, track.State.Delay, track.DelayGain);
    }

    private static bool Send(Span<float> bus, ReadOnlySpan<float> mix, ParameterSmoother amount, float target)
    {
        amount.SetTarget(target);
        if (target == 0f && amount.IsSettled)
            return false;
        for (var i = 0; i < mix.Length; i += 2)
        {
            var gain = amount.Process();
            bus[i] += mix[i] * gain;
            bus[i + 1] += mix[i + 1] * gain;
        }
        return true;
    }

    private bool AddFaded(Span<float> mix, TrackPlan track, in Voice voice, bool fadeIn)
    {
        var part = clipMix.AsSpan(0, mix.Length);
        part.Clear();
        var complete = MixClips(part, track, voice);
        for (var i = 0; i < part.Length; i++)
            mix[i] += part[i] * (fadeIn ? weights[i / 2] : 1f - weights[i / 2]);
        return complete;
    }

    private static bool MixClips(Span<float> mix, TrackPlan track, in Voice voice)
    {
        if (!voice.IsPlaying)
            return true;
        var complete = true;
        foreach (var clip in track.Clips)
            complete &= MixClip(mix, clip, voice.Position);
        return complete;
    }

    private static bool MixClip(Span<float> mix, ClipPlan clip, long position)
    {
        var source = clip.Source;
        // In frames from the start of the clip. The file could have become shorter than it was.
        var at = Math.Max(0, position - clip.Start);
        var end = Math.Min(Math.Min(clip.Length, source.Frames - clip.Offset), position + mix.Length / 2 - clip.Start);
        var complete = true;
        while (at < end)
        {
            var (index, first) = Math.DivRem(clip.Offset + at, AudioSource.BlockFrames);
            var count = (int)Math.Min(end - at, AudioSource.BlockFrames - first);
            if (source.GetBlock(index) is { } block)
            {
                var output = mix.Slice((int)(clip.Start + at - position) * 2, count * 2);
                var right = source.Channels - 1;
                for (var i = 0; i < count; i++)
                {
                    var gain = clip.Gain * GetFade(clip, at + i);
                    var sample = ((int)first + i) * source.Channels;
                    output[i * 2] += block[sample] * gain;
                    output[i * 2 + 1] += block[sample + right] * gain;
                }
            }
            else
            {
                complete = false;
            }
            at += count;
        }
        return complete;
    }

    /// <summary>In a straight line, so overlapping one clip's fade out with the next one's fade in keeps the level the same.</summary>
    private static float GetFade(ClipPlan clip, long at)
    {
        var gain = at < clip.FadeIn ? at / (float)clip.FadeIn : 1f;
        var left = clip.Length - at;
        return left < clip.FadeOut ? gain * left / clip.FadeOut : gain;
    }
}
