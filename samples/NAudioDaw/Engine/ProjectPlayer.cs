using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>
/// Plays a project, which can be edited at the same time. Three threads work together: the window's
/// thread asks for changes, a disk thread opens files and loads audio ahead of time, and the audio
/// thread calls <see cref="Read"/>, which never waits for either of them.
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
    private readonly DiskCache cache = new();
    private readonly Mixer mixer;
    private readonly Thread diskThread;
    private readonly AutoResetEvent wake = new(false);
    private readonly Lock gate = new();

    // Guarded by the gate.
    private Project project;
    private string folder;
    private long seekTarget;

    private volatile int requested; // counts the changes that have been asked for
    private volatile int requestedSeek;
    private volatile bool wantsPlaying;
    private volatile bool isDisposed;
    private volatile Cue? cue;

    // Belong to the audio thread. Others only read the volatile ones.
    private Cue? applied;
    private Voice voice;
    private Voice old;
    private int faded = int.MaxValue;
    private volatile int appliedSeek;
    private long position;
    private long bufferedTo;
    private int dropouts;

    public ProjectPlayer(Project project, string folder)
    {
        this.project = project;
        this.folder = Path.GetFullPath(folder);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(project.SampleRate, 2);
        nearFrames = project.SampleRate / 4;
        aheadFrames = project.SampleRate * 2;
        mixer = new Mixer(project.SampleRate);
        requested = 1;
        diskThread = new Thread(LoadAudio) { IsBackground = true, Name = "DAW disk" };
        diskThread.Start();
    }

    public WaveFormat WaveFormat { get; }

    public bool IsPlaying => wantsPlaying;

    /// <summary>The next frame to play.</summary>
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

    /// <summary>The changes so far have been loaded, and are ready for the audio thread.</summary>
    internal bool IsReady => cue?.Revision == requested;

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

    /// <summary>Starts as soon as the audio is loaded.</summary>
    public void Play() => wantsPlaying = true;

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

    public int Read(Span<float> buffer)
    {
        var done = 0;
        while (done < buffer.Length)
        {
            if (faded >= mixer.FadeFrames)
                TakeChanges();
            var frames = Math.Min((buffer.Length - done) / 2, Mixer.MaxFrames);
            if (faded < mixer.FadeFrames)
                frames = Math.Min(frames, mixer.FadeFrames - faded);
            if (frames == 0)
                break;
            if (!mixer.Render(buffer.Slice(done, frames * 2), voice, old, faded))
                Interlocked.Increment(ref dropouts);
            voice = voice.Advance(frames);
            old = old.Advance(frames);
            Interlocked.Exchange(ref position, voice.Position);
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

    private void TakeChanges()
    {
        var next = voice;
        var latest = cue;
        var hasSought = false;
        if (latest != null && latest != applied)
        {
            applied = latest;
            next = next with { Plan = latest.Plan };
            if (latest.Seek != appliedSeek)
            {
                next = next with { Position = latest.Position };
                Interlocked.Exchange(ref position, latest.Position);
                hasSought = true;
            }
        }
        // Once started, it goes on through later changes. To start, it must have them all.
        next = next with { IsPlaying = wantsPlaying && (voice.IsPlaying || (latest != null && latest.Revision == requested)) };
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
        while (!isDisposed)
        {
            Project project;
            string folder;
            int revision, seek;
            long target, from;
            lock (gate)
            {
                (project, folder, revision, seek, target) = (this.project, this.folder, requested, requestedSeek, seekTarget);
                from = Position;
            }

            if (plan == null || project != planned || folder != plannedFolder)
                (plan, planned, plannedFolder) = (cache.MakePlan(project, folder), project, folder);
            if (cue?.Revision != revision)
            {
                if (!cache.Load(plan, from, from + nearFrames, () => isDisposed || requested != revision))
                    continue;
                cue = new Cue(plan, seek, target, revision);
            }
            if (!cache.Load(plan, from, from + aheadFrames, () => isDisposed || requested != revision))
                continue;
            Interlocked.Exchange(ref bufferedTo, from + aheadFrames);
            cache.Trim(KeepMilliseconds);
            if (requested == revision)
                wake.WaitOne(PollMilliseconds);
        }
    }

    /// <summary>A change that is ready to play. Each has the latest of everything, so it doesn't matter if one is missed.</summary>
    private sealed record Cue(RenderPlan Plan, int Seek, long Position, int Revision);
}
