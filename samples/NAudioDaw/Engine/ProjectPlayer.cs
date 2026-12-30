using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>
/// Plays a project, which can be edited at the same time. Three threads work together: the window's
/// thread asks for changes, a disk thread opens files and loads audio ahead of time, and the audio
/// thread calls <see cref="Read(Span{float})"/>, which never waits for either of them.
/// </summary>
/// <remarks>
/// The disk thread passes each change on only when it has loaded what is needed to play it, so edits
/// and seeks don't leave gaps. The old sound carries on until then.
/// </remarks>
public sealed class ProjectPlayer : ISampleProvider, IDisposable
{
    private const int KeepMilliseconds = 2000;
    private const int PollMilliseconds = 20;

    private readonly int nearFrames;
    private readonly int aheadFrames;
    private readonly DiskCache cache;
    private readonly Mixer mixer;
    private readonly Metronome metronome;
    private readonly Thread diskThread;
    private readonly AutoResetEvent wake = new(false);
    private readonly Lock gate = new();

    // Guarded by the gate.
    private Project project;
    private string folder;
    private long seekTarget;
    private LoopRange? wantedLoop;
    private int refresh;

    private volatile int requested; // counts the changes that have been asked for
    private volatile int requestedSeek;
    private volatile bool wantsPlaying;
    private volatile bool wantsMetronome;
    private volatile int wantedCountIn;
    private volatile bool isDisposed;
    private volatile Cue? cue;

    // Belong to the audio thread. Others only read the volatile ones.
    private Cue? applied;
    private Voice voice;
    private Voice old;
    private int faded = int.MaxValue;
    private LoopRange? loop;
    private bool hasLooped; // and is still fading
    private bool isCountingIn;
    private int countIn; // frames left
    private volatile bool isRunning;
    private volatile int appliedSeek;
    private long position;
    private long bufferedTo;
    private int dropouts;

    /// <param name="project">What to play.</param>
    /// <param name="folder">The project's folder.</param>
    /// <param name="plugins">Has its plug-ins, which must outlast this.</param>
    public ProjectPlayer(Project project, string folder, PluginRack? plugins = null)
    {
        cache = new DiskCache(plugins);
        this.project = project;
        this.folder = Path.GetFullPath(folder);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(project.SampleRate, 2);
        nearFrames = project.SampleRate / 4;
        aheadFrames = project.SampleRate * 2;
        mixer = new Mixer(project.SampleRate);
        metronome = new Metronome(project.SampleRate);
        requested = 1;
        diskThread = new Thread(LoadAudio) { IsBackground = true, Name = "DAW disk" };
        diskThread.Start();
    }

    public WaveFormat WaveFormat { get; }

    public bool IsPlaying => wantsPlaying;

    /// <summary>Whether the audio thread is playing or counting in. It takes a moment to notice <see cref="Play"/> and <see cref="Stop"/>.</summary>
    public bool IsRunning => isRunning;

    /// <summary>Click on each beat. A count-in always does.</summary>
    public bool HasMetronome
    {
        get => wantsMetronome;
        set => wantsMetronome = value;
    }

    /// <summary>The next frame to play. During a count-in, it runs up to where playing starts, and can be less than zero.</summary>
    public long Position
    {
        get
        {
            lock (gate)
                return appliedSeek == requestedSeek ? Interlocked.Read(ref position) : seekTarget;
        }
    }

    /// <summary>How many times the disk was too slow, leaving a gap in the sound.</summary>
    public int Dropouts => Volatile.Read(ref dropouts);

    /// <summary>The files that can't be played, and why.</summary>
    public IReadOnlyList<string> Problems => cue?.Plan.FindProblems() ?? [];

    /// <summary>How much later the sound comes out than <see cref="Position"/> says, in frames, as some effects look ahead.</summary>
    public int Latency => cue?.Plan.Latency ?? 0;

    /// <summary>The highest level of a track since this was last called.</summary>
    public float TakePeak(Guid track) => cue?.Plan.FindTrack(track)?.State.Meter.Take() ?? 0f;

    /// <summary>The highest levels of the finished mix since this was last called.</summary>
    public (float Left, float Right) TakeMasterPeaks() =>
        cue?.Plan.Master.Section is { } section ? (section.Left.Take(), section.Right.Take()) : default;

    /// <summary>How much an effect is turning the sound down, in dB.</summary>
    public float GetGainReduction(Guid effect) => cue?.Plan.FindEffect(effect)?.Unit.GainReductionDb ?? 0f;

    /// <summary>
    /// Goes back to the start of a range whenever it reaches the end, or carries on as usual if this is
    /// null. It has to be at least a few hundredths of a second long. Playing from after it doesn't loop.
    /// </summary>
    public void SetLoop(LoopRange? range)
    {
        if (range is { } r && (r.Start < 0 || r.Length < mixer.FadeFrames * 4))
            throw new ArgumentException("The loop is too short.", nameof(range));
        lock (gate)
        {
            if (wantedLoop == range)
                return;
            wantedLoop = range;
            requested++;
        }
        wake.Set();
    }

    /// <summary>The changes so far have been loaded, and are ready for the audio thread.</summary>
    public bool IsReady => cue?.Revision == requested;

    /// <summary>The audio is in memory up to here.</summary>
    internal long BufferedTo => Interlocked.Read(ref bufferedTo);

    /// <summary>Changes what is playing. The sample rate must stay the same.</summary>
    public void SetProject(Project project, string folder)
    {
        if (project.SampleRate != WaveFormat.SampleRate)
            throw new ArgumentException("A player can't change its sample rate.", nameof(project));
        lock (gate)
        {
            this.project = project;
            this.folder = Path.GetFullPath(folder);
            requested++;
        }
        wake.Set();
    }

    /// <summary>Works out the timing of the mix again, after a plug-in has changed its latency.</summary>
    public void RefreshEffects()
    {
        lock (gate)
        {
            refresh++;
            requested++;
        }
        wake.Set();
    }

    /// <summary>Starts as soon as the audio is loaded.</summary>
    /// <param name="countInFrames">How long to count in for first, with only the metronome playing.</param>
    public void Play(int countInFrames = 0)
    {
        wantedCountIn = countInFrames;
        wantsPlaying = true;
    }

    /// <summary>Stops where it is.</summary>
    public void Stop() => wantsPlaying = false;

    public void Seek(long frame)
    {
        lock (gate)
        {
            seekTarget = Math.Max(0, frame);
            requestedSeek++;
            requested++;
        }
        wake.Set();
    }

    public int Read(Span<float> buffer) => Read(buffer, null, out _);

    /// <summary>Plays the next part along with the inputs.</summary>
    /// <param name="buffer">Stereo output.</param>
    /// <param name="live">Has the inputs for the same frames, or null if there are none.</param>
    /// <param name="running">When it was playing or counting in.</param>
    internal int Read(Span<float> buffer, LiveAudio? live, out RunningPart running)
    {
        running = default;
        var done = 0;
        while (done < buffer.Length)
        {
            if (faded >= mixer.FadeFrames)
            {
                TakeChanges();
                Loop();
            }
            var frames = Math.Min((buffer.Length - done) / 2, Mixer.MaxFrames);
            if (faded < mixer.FadeFrames)
                frames = Math.Min(frames, mixer.FadeFrames - faded);
            else if (voice.IsPlaying && loop is { } range && voice.Position < range.End - mixer.FadeFrames)
                frames = (int)Math.Min(frames, range.End - mixer.FadeFrames - voice.Position);
            if (isCountingIn)
                frames = Math.Min(frames, countIn);
            if (frames == 0)
                break;
            var part = buffer.Slice(done, frames * 2);
            if (!mixer.Render(part, voice, old, faded, live, done / 2))
                Interlocked.Increment(ref dropouts);
            if (voice.IsPlaying || isCountingIn)
            {
                var at = voice.Position - countIn;
                if (isCountingIn || wantsMetronome)
                    metronome.Mix(part, at - voice.Plan!.Latency, voice.Plan.Grid);
                if (running.Frames == 0)
                    running = new RunningPart(done / 2, frames, at);
                else if (running.Position + running.Frames == at)
                    running = running with { Frames = running.Frames + frames };
            }
            voice = voice.Advance(frames);
            old = old.Advance(frames);
            countIn = Math.Max(0, countIn - frames);
            Interlocked.Exchange(ref position, hasLooped && loop is { } l ? Math.Max(l.Start, voice.Position) : voice.Position - countIn);
            if (faded < mixer.FadeFrames)
                faded += frames;
            done += frames * 2;
        }
        return done;
    }

    public void Dispose()
    {
        if (isDisposed)
            return;
        isDisposed = true;
        wake.Set();
        diskThread.Join();
        wake.Dispose();
        cache.Dispose();
    }

    /// <summary>
    /// The next time round fades in just before it begins, while the end of this one fades out. That
    /// way the first beat is as loud as ever, and the timing is exact.
    /// </summary>
    private void Loop()
    {
        hasLooped = false;
        // Another fade could have made it a little late.
        if (faded < mixer.FadeFrames || !voice.IsPlaying || loop is not { } range
            || voice.Position < range.End - mixer.FadeFrames || voice.Position > range.End)
            return;
        old = voice;
        faded = 0;
        voice = voice with { Position = voice.Position - range.Length };
        hasLooped = true;
    }

    private void TakeChanges()
    {
        var next = voice;
        var latest = cue;
        var hasSought = false;
        if (latest != null && latest != applied)
        {
            applied = latest;
            next = next with { Plan = latest.Plan };
            loop = latest.Loop;
            if (latest.Seek != appliedSeek)
            {
                next = next with { Position = latest.Position };
                Interlocked.Exchange(ref position, latest.Position);
                hasSought = true;
            }
        }
        // Once started, it goes on through later changes. To start, it must have them all.
        var isReady = voice.IsPlaying || isCountingIn || (latest != null && latest.Revision == requested);
        if (!wantsPlaying)
        {
            (isCountingIn, countIn) = (false, 0);
        }
        else if (isReady && !voice.IsPlaying && !isCountingIn)
        {
            countIn = wantedCountIn;
            isCountingIn = countIn > 0;
        }
        next = next with { IsPlaying = wantsPlaying && isReady && countIn == 0 };
        if (next.IsPlaying)
            isCountingIn = false;
        isRunning = next.IsPlaying || isCountingIn;
        if (!isRunning || isCountingIn)
            Interlocked.Exchange(ref position, next.Position - countIn);
        // After the position, so that nobody sees the old one.
        if (hasSought)
            appliedSeek = latest!.Seek;
        if (next == voice)
            return;
        // Starting from silence needs no fade, which would soften the first beat.
        if (voice.IsPlaying)
        {
            old = voice;
            faded = 0;
        }
        voice = next;
    }

    private void LoadAudio()
    {
        RenderPlan? plan = null;
        Project? planned = null;
        string? plannedFolder = null;
        var plannedRefresh = 0;
        while (!isDisposed)
        {
            Project project;
            string folder;
            int revision, seek, refresh;
            long target, from;
            LoopRange? range;
            lock (gate)
            {
                (project, folder, revision, seek, target, range, refresh) = (this.project, this.folder, requested, requestedSeek, seekTarget, wantedLoop, this.refresh);
                from = Position;
            }

            if (plan == null || project != planned || folder != plannedFolder || refresh != plannedRefresh)
                (plan, planned, plannedFolder, plannedRefresh) = (cache.MakePlan(project, folder), project, folder, refresh);
            if (cue?.Revision != revision)
            {
                if (!Load(nearFrames))
                    continue;
                cue = new Cue(plan, seek, target, range, revision);
            }
            if (!Load(aheadFrames))
                continue;
            Interlocked.Exchange(ref bufferedTo, from + aheadFrames);
            cache.Trim(KeepMilliseconds);
            if (requested == revision)
                wake.WaitOne(PollMilliseconds);

            // What comes next, and once that reaches the end of a loop, the start of it again.
            bool Load(int frames)
            {
                var to = from + frames;
                if (range is not { } r || from > r.End || to <= r.End - mixer.FadeFrames)
                    return cache.Load(plan, from, to, ShouldStop);
                return cache.Load(plan, from, r.End, ShouldStop)
                    && cache.Load(plan, Math.Max(0, r.Start - mixer.FadeFrames), Math.Min(r.End, r.Start + to - r.End + mixer.FadeFrames), ShouldStop);
            }

            bool ShouldStop() => isDisposed || requested != revision;
        }
    }

    /// <summary>A change that is ready to play. Each has the latest of everything, so it doesn't matter if one is missed.</summary>
    private sealed record Cue(RenderPlan Plan, int Seek, long Position, LoopRange? Loop, int Revision);
}

/// <summary>Part of the timeline to play over and over, in frames.</summary>
public readonly record struct LoopRange(long Start, long End)
{
    public long Length => End - Start;

    public bool Contains(long frame) => frame >= Start && frame < End;
}
