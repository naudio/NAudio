using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// The whole rig: input trim, pedals, amp, tone controls and cabinet in mono, then pedals and master
/// volume in stereo. It knows nothing about devices or the UI, so ASIO, file playback
/// and the tests all run the same code.
/// </summary>
/// <remarks>
/// <see cref="Process"/> runs on the audio thread. Everything else belongs to one control
/// thread. Knob changes travel through a queue that the audio thread empties before
/// each block.
/// </remarks>
public sealed class RigChain
{
    /// <summary>The most frames the effects are given at once; longer buffers are split.</summary>
    public const int BlockFrames = 512;

    private readonly ParameterDispatchQueue queue = new(1024);
    private readonly GainEffect input = new();
    private readonly GainEffect master = new() { GainDb = -6f }; // headroom for a boost from the pedals
    private readonly ParameterSmoother mute = new();
    private readonly float[] mono = new float[BlockFrames];
    private readonly FadingSlot beforeSlot = new();
    private readonly FadingSlot afterSlot = new();
    private readonly RigPedal levels;
    private PedalRow beforeAmp = new([]);
    private PedalRow afterAmp = new([]);
    private bool running;
    private volatile bool muted;
    private uint noise = 1;
    private float inputPeak;
    private float outputPeak;

    public RigChain(IReadOnlyList<RigPedal> beforeAmp, IReadOnlyList<RigPedal> afterAmp)
    {
        SetPedals(beforeAmp, afterAmp);
        InputGain = EffectParameter.Continuous("Input", "dB", -20f, 20f, () => input.GainDb, v => input.GainDb = v);
        MasterGain = EffectParameter.Continuous("Master", "dB", -40f, 20f, () => master.GainDb, v => master.GainDb = v);
        levels = new RigPedal("Levels", input, InputGain, MasterGain);
    }

    public EffectParameter InputGain { get; }

    public EffectParameter MasterGain { get; }

    public FadingSlot Amp { get; } = new();

    /// <summary>The amp's bass, middle and treble, which stay as they are when the amp is changed.</summary>
    public RigPedal AmpTone { get; } = PedalCatalog.CreateAmpTone();

    public FadingSlot Cabinet { get; } = new();

    /// <summary>Hears the guitar before anything else does, so it works while muted.</summary>
    public Tuner Tuner { get; } = new();

    public int SampleRate { get; private set; }

    /// <summary>Silences the output, with a short fade.</summary>
    public bool Muted
    {
        get => muted;
        set => muted = value;
    }

    /// <summary>
    /// Changes which pedals are on the board and their order, with a short fade on each
    /// side of the amp that changes. Pedals already there carry on with their sound intact,
    /// as long as they stay on the same side. Don't put back a pedal that was taken off or
    /// move one to the other side: the audio thread may not have finished with it, so make
    /// a copy.
    /// </summary>
    public void SetPedals(IReadOnlyList<RigPedal> before, IReadOnlyList<RigPedal> after)
    {
        if (before.Concat(after).Distinct().Count() != before.Count + after.Count
            || before.Intersect(afterAmp.Pedals).Any() || after.Intersect(beforeAmp.Pedals).Any())
            throw new ArgumentException("A pedal can only be in one place.");
        beforeAmp = Replace(beforeSlot, beforeAmp, before, channels: 1);
        afterAmp = Replace(afterSlot, afterAmp, after, channels: 2);
    }

    /// <summary>
    /// Prepares every stage and starts routing knob changes to the audio thread. Call
    /// before audio starts, and <see cref="End"/> after it has stopped.
    /// </summary>
    public void Begin(int sampleRate)
    {
        End();
        SampleRate = sampleRate;
        inputPeak = outputPeak = 0f;
        var monoFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
        var stereoFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
        FadingSlot.Prepare(input, monoFormat);
        beforeSlot.Configure(monoFormat);
        Amp.Configure(monoFormat);
        FadingSlot.Prepare(AmpTone, monoFormat);
        Cabinet.Configure(monoFormat);
        afterSlot.Configure(stereoFormat);
        FadingSlot.Prepare(master, stereoFormat);
        mute.Configure(sampleRate);
        mute.Reset(muted ? 0f : 1f);
        Tuner.Begin(sampleRate);
        ForEachControl(queue.Attach);
        running = true;
    }

    /// <summary>Applies any changes still queued, and lets later ones take effect directly.</summary>
    public void End()
    {
        running = false;
        Tuner.End();
        queue.Drain();
        ForEachControl(queue.Detach);
    }

    /// <summary>Runs the rig on a mono input, writing interleaved stereo.</summary>
    public void Process(ReadOnlySpan<float> guitar, Span<float> stereo)
    {
        if (stereo.Length != guitar.Length * 2)
            throw new ArgumentException("The output must hold two samples for each input sample.", nameof(stereo));
        queue.Drain();
        Tuner.Listen(guitar);
        while (!guitar.IsEmpty)
        {
            var frames = Math.Min(guitar.Length, BlockFrames);
            ProcessBlock(guitar[..frames], stereo[..(frames * 2)]);
            guitar = guitar[frames..];
            stereo = stereo[(frames * 2)..];
        }
    }

    /// <summary>The highest input level (1 = full scale) since the last call.</summary>
    public float TakeInputPeak() => Interlocked.Exchange(ref inputPeak, 0f);

    /// <summary>The highest output level (1 = full scale) since the last call.</summary>
    public float TakeOutputPeak() => Interlocked.Exchange(ref outputPeak, 0f);

    private void ProcessBlock(ReadOnlySpan<float> guitar, Span<float> stereo)
    {
        var block = mono.AsSpan(0, guitar.Length);
        // Filters fed with pure silence decay into the denormal range, where arithmetic is
        // many times slower. Noise at -180 dB keeps every stage out of it.
        for (var i = 0; i < block.Length; i++)
        {
            noise = noise * 1664525 + 1013904223;
            block[i] = guitar[i] + (int)noise * (1e-9f / int.MaxValue);
        }
        input.Process(block);
        inputPeak = MathF.Max(inputPeak, Peak(block));
        beforeSlot.Process(block);
        Amp.Process(block);
        AmpTone.Process(block);
        Cabinet.Process(block);

        for (var i = 0; i < block.Length; i++)
            stereo[i * 2] = stereo[i * 2 + 1] = block[i];
        afterSlot.Process(stereo);
        master.Process(stereo);

        mute.SetTarget(muted ? 0f : 1f);
        for (var i = 0; i < stereo.Length; i += 2)
        {
            var gain = mute.Process();
            stereo[i] *= gain;
            stereo[i + 1] *= gain;
        }

        var peak = Peak(stereo);
        if (!float.IsFinite(peak))
        {
            // One bad sample would otherwise circulate in the feedback paths for ever.
            stereo.Clear();
            ResetEffects();
            peak = 0f;
        }
        outputPeak = MathF.Max(outputPeak, peak);
    }

    private void ResetEffects()
    {
        input.Reset();
        beforeSlot.Reset();
        Amp.Reset();
        AmpTone.Reset();
        Cabinet.Reset();
        afterSlot.Reset();
        master.Reset();
    }

    private PedalRow Replace(FadingSlot slot, PedalRow old, IReadOnlyList<RigPedal> pedals, int channels)
    {
        if (old.Pedals.SequenceEqual(pedals))
            return old;
        if (running)
        {
            var format = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, channels);
            foreach (var pedal in pedals.Except(old.Pedals))
            {
                FadingSlot.Prepare(pedal, format);
                queue.Attach(pedal);
            }
            foreach (var pedal in old.Pedals.Except(pedals))
                queue.Detach(pedal);
        }
        var row = new PedalRow(pedals);
        slot.LoadPrepared(row);
        return row;
    }

    private void ForEachControl(Action<IParameterized> action)
    {
        action(levels);
        action(AmpTone);
        foreach (var pedal in beforeAmp.Pedals.Concat(afterAmp.Pedals))
            action(pedal);
    }

    /// <summary>The largest magnitude; NaN if the block contains one.</summary>
    private static float Peak(ReadOnlySpan<float> block)
    {
        var peak = 0f;
        foreach (var sample in block)
            peak = MathF.Max(peak, MathF.Abs(sample)); // MathF.Max propagates NaN
        return peak;
    }
}
