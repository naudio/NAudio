using System;
using System.Collections.Generic;
using System.Threading;
using NAudio.Dsp;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// The whole rig: input trim, pedals, amp and cabinet in mono, then pedals and master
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
    private readonly RigPedal[] beforeAmp;
    private readonly RigPedal[] afterAmp;
    private readonly RigPedal levels;
    private volatile bool muted;
    private float inputPeak;
    private float outputPeak;

    public RigChain(IReadOnlyList<RigPedal> beforeAmp, IReadOnlyList<RigPedal> afterAmp)
    {
        this.beforeAmp = [.. beforeAmp];
        this.afterAmp = [.. afterAmp];
        InputGain = EffectParameter.Continuous("Input", "dB", -20f, 20f, () => input.GainDb, v => input.GainDb = v);
        MasterGain = EffectParameter.Continuous("Master", "dB", -40f, 20f, () => master.GainDb, v => master.GainDb = v);
        levels = new RigPedal("Levels", input, InputGain, MasterGain);
    }

    public EffectParameter InputGain { get; }

    public EffectParameter MasterGain { get; }

    public FadingSlot Amp { get; } = new();

    public FadingSlot Cabinet { get; } = new();

    public int SampleRate { get; private set; }

    /// <summary>Silences the output, with a short fade.</summary>
    public bool Muted
    {
        get => muted;
        set => muted = value;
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
        foreach (var pedal in beforeAmp)
            FadingSlot.Prepare(pedal.Effect, monoFormat);
        Amp.Configure(monoFormat);
        Cabinet.Configure(monoFormat);
        foreach (var pedal in afterAmp)
            FadingSlot.Prepare(pedal.Effect, stereoFormat);
        FadingSlot.Prepare(master, stereoFormat);
        mute.Configure(sampleRate);
        mute.Reset(muted ? 0f : 1f);
        ForEachControl(queue.Attach);
    }

    /// <summary>Applies any changes still queued, and lets later ones take effect directly.</summary>
    public void End()
    {
        queue.Drain();
        ForEachControl(queue.Detach);
    }

    /// <summary>Runs the rig on a mono input, writing interleaved stereo.</summary>
    public void Process(ReadOnlySpan<float> guitar, Span<float> stereo)
    {
        if (stereo.Length != guitar.Length * 2)
            throw new ArgumentException("The output must hold two samples for each input sample.", nameof(stereo));
        queue.Drain();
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
        guitar.CopyTo(block);
        input.Process(block);
        inputPeak = MathF.Max(inputPeak, Peak(block));
        foreach (var pedal in beforeAmp)
            pedal.Effect.Process(block);
        Amp.Process(block);
        Cabinet.Process(block);

        for (var i = 0; i < block.Length; i++)
            stereo[i * 2] = stereo[i * 2 + 1] = block[i];
        foreach (var pedal in afterAmp)
            pedal.Effect.Process(stereo);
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
        foreach (var pedal in beforeAmp)
            pedal.Effect.Reset();
        Amp.Reset();
        Cabinet.Reset();
        foreach (var pedal in afterAmp)
            pedal.Effect.Reset();
        master.Reset();
    }

    private void ForEachControl(Action<IParameterized> action)
    {
        action(levels);
        foreach (var pedal in beforeAmp)
            action(pedal);
        foreach (var pedal in afterAmp)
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
