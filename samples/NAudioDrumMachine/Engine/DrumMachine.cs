using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioDrumMachine.Engine;

/// <summary>
/// The whole drum machine as a sample provider: sixteen pads, a step sequencer, the effects and
/// a limiter on the output. <see cref="Hit"/>, <see cref="Play"/>, <see cref="Stop"/> and the settings can
/// be used from any thread while it plays.
/// </summary>
public sealed class DrumMachine : ISampleProvider
{
    /// <summary>A <see cref="VolumeDb"/> of this or less is silent.</summary>
    public const float SilentDb = -60f;

    public const int PatternCount = 8;

    private const int MaxVoices = 48;
    private const int MaxBlockFrames = 512;

    private readonly DrumPad[] pads; // an array, as going through a list with foreach allocates
    private readonly DrumVoice[] voices = new DrumVoice[MaxVoices];
    private readonly ConcurrentQueue<(int Pad, int Velocity, bool IsAudition)> liveHits = new();
    private readonly int[] hitCounts = new int[DrumPattern.Pads];
    private readonly StepClock clock = new();
    private readonly GainEffect volume = new();
    private readonly LimiterEffect limiter = new() { LookaheadMs = 1f }; // short, as it delays live playing
    private long hitsStarted;
    private volatile bool isPlaying;
    private int restarts;
    private int restartsSeen;
    private int currentStep = -1;
    private int selectedPattern;
    private int playingPattern;
    private float volumeDb;
    private float peak;

    public DrumMachine(IReadOnlyList<DrumPad> pads, int sampleRate)
    {
        if (pads.Count != DrumPattern.Pads)
            throw new ArgumentException($"There should be {DrumPattern.Pads} pads.", nameof(pads));
        Pads = pads;
        this.pads = [.. pads];
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
        for (var i = 0; i < voices.Length; i++)
            voices[i] = new DrumVoice(sampleRate);
        Effects.Configure(WaveFormat, MaxBlockFrames);
        volume.Configure(WaveFormat);
        limiter.Configure(WaveFormat);
    }

    public WaveFormat WaveFormat { get; }

    public IReadOnlyList<DrumPad> Pads { get; }

    public IReadOnlyList<DrumPattern> Patterns { get; } = [.. Enumerable.Range(0, PatternCount).Select(_ => new DrumPattern())];

    /// <summary>The pattern to play. A change while playing waits for the end of the one that is playing.</summary>
    public int SelectedPattern
    {
        get => Volatile.Read(ref selectedPattern);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, PatternCount);
            Volatile.Write(ref selectedPattern, value);
        }
    }

    /// <summary>The selected pattern.</summary>
    public DrumPattern Pattern => Patterns[SelectedPattern];

    /// <summary>The pattern that is being played, or -1 when stopped.</summary>
    public int PlayingPattern => CurrentStep < 0 ? -1 : Volatile.Read(ref playingPattern);

    /// <summary>How many frames late the output is, because the limiter looks ahead.</summary>
    public int LatencyFrames => limiter.LatencySamples;

    public EffectRack Effects { get; } = new();

    public double Tempo
    {
        get => clock.Tempo;
        set => Effects.Tempo = clock.Tempo = Math.Clamp(value, 30, 300);
    }

    /// <inheritdoc cref="StepClock.Swing"/>
    public double Swing
    {
        get => clock.Swing;
        set => clock.Swing = Math.Clamp(value, 0, 0.75);
    }

    public float VolumeDb
    {
        get => volumeDb;
        set
        {
            volumeDb = value;
            volume.LinearGain = value <= SilentDb ? 0f : MathF.Pow(10f, value / 20f);
        }
    }

    public bool IsPlaying => isPlaying;

    /// <summary>The step that was last played, or -1 when stopped.</summary>
    public int CurrentStep => Volatile.Read(ref currentStep);

    /// <summary>Starts the pattern from its first step.</summary>
    public void Play()
    {
        Interlocked.Increment(ref restarts);
        isPlaying = true;
    }

    /// <summary>Stops the pattern, and lets the sounds that are playing ring out.</summary>
    public void Stop() => isPlaying = false;

    /// <summary>Plays a pad as soon as possible.</summary>
    /// <param name="pad">Its index in <see cref="Pads"/>.</param>
    /// <param name="velocity">How hard, from 1 to 127.</param>
    public void Hit(int pad, int velocity) => Enqueue(pad, velocity, false);

    /// <summary>Plays a pad to hear its sound, cutting off anything it was already playing.</summary>
    public void Audition(int pad) => Enqueue(pad, DrumPattern.NormalHit, true);

    private void Enqueue(int pad, int velocity, bool isAudition)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pad);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pad, Pads.Count);
        liveHits.Enqueue((pad, Math.Clamp(velocity, 1, 127), isAudition));
    }

    /// <summary>How many times a pad has been played, by the pattern or by hand. Lets the window light it up.</summary>
    public int HitCount(int pad) => Volatile.Read(ref hitCounts[pad]);

    /// <summary>The highest output level since the last call.</summary>
    public float TakePeak() => Interlocked.Exchange(ref peak, 0f);

    public int Read(Span<float> buffer)
    {
        var output = buffer[..(buffer.Length / 2 * 2)];
        for (var start = 0; start < output.Length; start += MaxBlockFrames * 2)
            ReadBlock(output.Slice(start, Math.Min(MaxBlockFrames * 2, output.Length - start)));

        var highest = peak;
        foreach (var x in output)
            highest = MathF.Max(highest, MathF.Abs(x));
        Volatile.Write(ref peak, highest);
        return output.Length;
    }

    private void ReadBlock(Span<float> output)
    {
        UpdateMutes();
        while (liveHits.TryDequeue(out var hit))
        {
            if (hit.IsAudition)
            {
                foreach (var voice in voices)
                    voice.Stop(pads[hit.Pad]);
            }
            Start(hit.Pad, hit.Velocity);
        }

        var playing = isPlaying;
        if (!playing)
            Volatile.Write(ref currentStep, -1);
        if (restartsSeen != Volatile.Read(ref restarts))
        {
            restartsSeen = Volatile.Read(ref restarts);
            clock.Restart();
        }

        // Each step starts on its own sample, so mix up to it, start its hits, and carry on.
        var buses = Effects.Prepare(output);
        var done = 0;
        while (playing)
        {
            clock.Length = Patterns[playingPattern].Length;
            var isStep = clock.TryAdvance(buses.Frames - done, WaveFormat.SampleRate, out var offset, out var step);
            MixVoices(buses.Slice(done, offset));
            done += offset;
            if (!isStep)
                break;
            PlayStep(step);
        }
        MixVoices(buses.Slice(done, buses.Frames - done));

        Effects.Process(output);
        volume.Process(output);
        limiter.Process(output);
    }

    private void UpdateMutes()
    {
        var anySoloed = false;
        foreach (var pad in pads)
            anySoloed |= pad.IsSoloed;
        foreach (var pad in pads)
            pad.IsAudible = anySoloed ? pad.IsSoloed : !pad.IsMuted;
    }

    private void PlayStep(int step)
    {
        if (step == 0)
            Volatile.Write(ref playingPattern, SelectedPattern);
        var pattern = Patterns[playingPattern];
        Volatile.Write(ref currentStep, step);
        for (var pad = 0; pad < Pads.Count; pad++)
        {
            var velocity = pattern[pad, step];
            if (velocity > 0)
                Start(pad, velocity);
        }
    }

    private void Start(int index, int velocity)
    {
        var pad = Pads[index];
        var group = pad.ChokeGroup;
        var chosen = voices[0];
        foreach (var voice in voices)
        {
            if (group != 0)
                voice.Choke(group);
            // Take a free voice, or the oldest if they are all busy.
            if (chosen.IsActive && (!voice.IsActive || voice.Order < chosen.Order))
                chosen = voice;
        }
        chosen.Start(pad, velocity, hitsStarted++);
        Interlocked.Increment(ref hitCounts[index]);
    }

    private void MixVoices(MixBuses buses)
    {
        if (buses.Frames == 0)
            return;
        foreach (var voice in voices)
        {
            if (voice.IsActive)
                voice.Mix(buses);
        }
    }
}
