using System;
using System.Collections.Generic;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NAudioMediaPlayer.Engine;

/// <summary>What can be heard at the moment.</summary>
/// <param name="Track">Null if nothing has been played, or it was stopped.</param>
/// <param name="Position">How far through the track it is.</param>
/// <param name="IsFinished">There is nothing more to play.</param>
public readonly record struct PlayerStatus(Track? Track, TimeSpan Position, bool IsFinished);

/// <summary>
/// Plays one track after another without a gap. A thread opens and decodes the files about a second ahead, so the
/// audio thread only copies. When it reaches the end of a track, it asks what is next.
/// </summary>
public sealed class Player : ISampleProvider, IDisposable
{
    private const int ChunkFrames = 1024;
    private const double FadeSeconds = 0.005;
    private const double VolumeSeconds = 0.02;

    private readonly Func<Track, bool, Track?> findNext;
    private readonly Func<string, TrackReader> open;
    private readonly Thread thread;
    private readonly int fadeFrames;

    // Everything here is shared, and only used inside the lock.
    private readonly Lock gate = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly float[] ring;
    private readonly int capacity;
    private readonly List<Marker> markers = [];
    private readonly RecentAudio recent;
    private readonly PlayerEqualizer equalizer = new();
    private long written;
    private long consumed;
    private int fadeInLeft;
    private bool isComplete = true;
    private bool isPaused;
    private bool isDisposed;
    private float pauseGain = 1;
    private float volume = 1;
    private float volumeGain = 1;
    private Request? request;
    private int version;

    // Only the decoding thread uses these.
    private readonly HashSet<Track> failed = [];
    private TrackReader? reader;
    private Track? readerTrack;
    private Segment? segment;
    private ISampleProvider? output;
    private int decodingVersion;

    /// <param name="sampleRate">The rate to play at. Tracks at other rates are converted.</param>
    /// <param name="findNext">
    /// Finds the track to play after another, or null to stop. The flag is true if that one couldn't be played.
    /// It is called on the decoding thread, about a second before the change is heard.
    /// </param>
    /// <param name="open">Opens a file, if not in the usual way.</param>
    public Player(int sampleRate, Func<Track, bool, Track?> findNext, Func<string, TrackReader>? open = null)
    {
        this.findNext = findNext;
        this.open = open ?? AudioFiles.Open;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
        capacity = sampleRate;
        ring = new float[capacity * 2];
        recent = new RecentAudio(sampleRate);
        SetEqualizer(EqualizerSettings.Flat);
        equalizer.Configure(WaveFormat);
        fadeFrames = Math.Max(1, (int)(sampleRate * FadeSeconds));
        thread = new Thread(Run) { IsBackground = true, Name = "Media player decoding" };
        thread.Start();
    }

    private readonly record struct Request(Track? Track, TimeSpan From);

    /// <summary>Where a track starts in the output.</summary>
    private readonly record struct Marker(long Frame, Track? Track, TimeSpan From);

    public WaveFormat WaveFormat { get; }

    /// <summary>How many times there was nothing ready to play in the middle of a track.</summary>
    public int Dropouts { get; private set; }

    public PlayerStatus Status
    {
        get
        {
            lock (gate)
            {
                if (markers.Count == 0)
                    return new PlayerStatus(null, TimeSpan.Zero, true);
                var index = markers.FindLastIndex(m => m.Frame <= consumed);
                if (index > 0)
                    markers.RemoveRange(0, index);
                var marker = markers[0];
                var position = marker.From + TimeSpan.FromSeconds((double)Math.Max(0, consumed - marker.Frame) / WaveFormat.SampleRate);
                if (marker.Track?.Duration is { } duration && position > duration)
                    position = duration;
                return new PlayerStatus(marker.Track, position, isComplete && consumed == written);
            }
        }
    }

    public bool IsPaused
    {
        get
        {
            lock (gate)
                return isPaused;
        }
        set
        {
            lock (gate)
                isPaused = value;
        }
    }

    /// <summary>From 0 to 1, as a multiple of the original level.</summary>
    public float Volume
    {
        get
        {
            lock (gate)
                return volume;
        }
        set
        {
            lock (gate)
                volume = Math.Clamp(value, 0, 1);
        }
    }

    /// <summary>Changes the equalizer. It works on what is about to be heard, rather than while decoding, so there is no delay.</summary>
    public void SetEqualizer(EqualizerSettings settings)
    {
        lock (gate)
            equalizer.Apply(settings);
    }

    /// <summary>Starts a track straight away, in place of anything that is playing. This also ends a pause.</summary>
    public void Play(Track track, TimeSpan from = default) => Send(new Request(track, from), false);

    /// <summary>Moves to another place in the current track. If it is paused, it stays paused.</summary>
    public void Seek(TimeSpan position)
    {
        if (Status.Track is { } track)
            Send(new Request(track, position < TimeSpan.Zero ? TimeSpan.Zero : position), null);
    }

    public void Stop() => Send(new Request(null, TimeSpan.Zero), false);

    /// <summary>Always fills the buffer, with silence if there is nothing to play.</summary>
    public int Read(Span<float> buffer)
    {
        var frames = buffer.Length / 2;
        lock (gate)
        {
            var ready = (int)Math.Min(frames, written - consumed);
            // Once it has faded out, a pause keeps the rest for later.
            if (isPaused)
                ready = Math.Min(ready, (int)Math.Ceiling(pauseGain * fadeFrames));
            for (var i = 0; i < ready; i++)
            {
                var index = (int)(consumed++ % capacity) * 2;
                buffer[i * 2] = ring[index];
                buffer[i * 2 + 1] = ring[index + 1];
            }
            buffer[(ready * 2)..].Clear();
            // When the audio runs out, silence lets the equalizer finish what it was doing.
            var heard = isPaused ? ready : frames;
            equalizer.Process(buffer[..(heard * 2)]);

            var pauseStep = 1f / fadeFrames;
            var levelStep = (float)(1 / (VolumeSeconds * WaveFormat.SampleRate));
            for (var i = 0; i < heard; i++)
            {
                pauseGain = Math.Clamp(pauseGain + (isPaused ? -pauseStep : pauseStep), 0, 1);
                volumeGain += Math.Clamp(volume - volumeGain, -levelStep, levelStep);
                var left = buffer[i * 2] * pauseGain;
                var right = buffer[i * 2 + 1] * pauseGain;
                // The volume doesn't change what is shown.
                recent.Add(left, right);
                buffer[i * 2] = left * volumeGain;
                buffer[i * 2 + 1] = right * volumeGain;
            }
            recent.FinishBlock(frames - heard);
            if (ready < frames)
            {
                if (isPaused)
                    pauseGain = 0;
                else if (!isComplete && markers.Count > 0 && consumed > markers[0].Frame)
                    Dropouts++;
                if (consumed == written)
                    volumeGain = volume;
            }
        }
        wake.Set();
        return buffer.Length;
    }

    /// <summary>Copies the stereo audio that is being heard now, before the volume, for showing on the screen.</summary>
    /// <param name="stereo">Where to put it. It can hold up to about a quarter of a second.</param>
    /// <param name="latency">How long the output takes to play what it reads.</param>
    public void CopyRecent(Span<float> stereo, TimeSpan latency)
    {
        lock (gate)
            recent.Copy(stereo, latency);
    }

    /// <summary>Waits until a read of this many frames would be all audio, or there is no more to come.</summary>
    internal bool WaitUntilReady(int frames, int milliseconds = 10000) => SpinWait.SpinUntil(() =>
    {
        lock (gate)
            return isComplete || written - consumed >= frames;
    }, milliseconds);

    public void Dispose()
    {
        lock (gate)
        {
            if (isDisposed)
                return;
            isDisposed = true;
        }
        wake.Set();
        // Something is very wrong if it takes this long. The thread won't keep the app open.
        if (thread.Join(TimeSpan.FromSeconds(3)))
            wake.Dispose();
    }

    private void Send(Request next, bool? pause)
    {
        lock (gate)
        {
            request = next;
            version++;
            isPaused = pause ?? isPaused;
            // Fade out what was about to be heard, and drop the rest.
            var keep = pauseGain > 0 ? (int)Math.Min(fadeFrames, written - consumed) : 0;
            for (var i = 0; i < keep; i++)
            {
                var index = (int)((consumed + i) % capacity) * 2;
                var gain = 1 - (i + 1f) / keep;
                ring[index] *= gain;
                ring[index + 1] *= gain;
            }
            written = consumed + keep;
            isComplete = false;
            markers.Clear();
            markers.Add(new Marker(written, next.Track, next.From));
        }
        wake.Set();
    }

    private void Run()
    {
        var chunk = new float[ChunkFrames * 2];
        while (true)
        {
            Request? next;
            bool hasSpace;
            lock (gate)
            {
                if (isDisposed)
                    break;
                next = request;
                request = null;
                if (next != null)
                    decodingVersion = version;
                hasSpace = capacity - (written - consumed) >= ChunkFrames;
            }
            if (next is { } wanted)
                Begin(wanted);
            else if (output != null && hasSpace)
                Continue(chunk);
            else
                wake.WaitOne();
        }
        reader?.Dispose();
    }

    private void Begin(Request wanted)
    {
        failed.Clear();
        if (wanted.Track is not { } track)
        {
            Close();
            Finish();
            return;
        }
        if ((reader != null && readerTrack == track) || TryOpen(track))
        {
            reader!.Seek(wanted.From);
            StartSegment(wanted.From);
        }
        else if (OpenNext(track, true))
            StartSegment(TimeSpan.Zero);
        else
            Finish();
    }

    private void Continue(float[] chunk)
    {
        var read = output!.Read(chunk);
        if (read > 0)
            Write(chunk.AsSpan(0, read));
        else if (segment!.HasNewRate)
            StartSegment(TimeSpan.Zero);
        else
            Finish();
    }

    /// <summary>Plays the open track, and those after it for as long as they have the same sample rate.</summary>
    private void StartSegment(TimeSpan from)
    {
        long start;
        lock (gate)
        {
            start = written;
            if (version == decodingVersion)
            {
                markers.Add(new Marker(start, readerTrack, from));
                // The start of a track is left alone, but the middle could click.
                fadeInLeft = from > TimeSpan.Zero ? fadeFrames : 0;
            }
        }
        segment = new Segment(this, reader!.SampleRate, start);
        output = segment.WaveFormat.SampleRate == WaveFormat.SampleRate ? segment : new WdlResamplingSampleProvider(segment, WaveFormat.SampleRate);
    }

    private void Finish()
    {
        output = null;
        segment = null;
        lock (gate)
            isComplete = version == decodingVersion;
    }

    private void Write(ReadOnlySpan<float> samples)
    {
        lock (gate)
        {
            if (version != decodingVersion)
                return;
            for (var i = 0; i < samples.Length; i += 2)
            {
                var gain = fadeInLeft > 0 ? 1 - (float)fadeInLeft-- / fadeFrames : 1;
                var index = (int)(written++ % capacity) * 2;
                ring[index] = samples[i] * gain;
                ring[index + 1] = samples[i + 1] * gain;
            }
        }
    }

    /// <summary>Opens the next track that works. Returns false if there isn't one.</summary>
    private bool OpenNext(Track after, bool skip)
    {
        while (!IsOutOfDate())
        {
            // Once every track has failed there is no point in going round again.
            if (findNext(after, skip) is not { } next || failed.Contains(next))
                break;
            if (TryOpen(next))
                return true;
            after = next;
            skip = true;
        }
        Close();
        return false;
    }

    private bool IsOutOfDate()
    {
        lock (gate)
            return isDisposed || version != decodingVersion;
    }

    private bool TryOpen(Track track)
    {
        Close();
        try
        {
            reader = open(track.Path);
            readerTrack = track;
            track.Duration = reader.Duration;
            track.SampleRate = reader.SampleRate;
            track.Error = null;
            return true;
        }
        catch (Exception ex)
        {
            // The file could be anything, and so could what a codec makes of it. The rest should still play.
            Close();
            track.Error = AudioFiles.Explain(ex);
            failed.Add(track);
            return false;
        }
    }

    private void Close()
    {
        reader?.Dispose();
        reader = null;
        readerTrack = null;
    }

    /// <summary>Several tracks joined together, before any change of sample rate.</summary>
    private sealed class Segment(Player player, int sampleRate, long start) : ISampleProvider
    {
        private long frames;
        private bool hasAudio;
        private bool hasEnded;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);

        /// <summary>It ended because the next track, which is open, has a different sample rate.</summary>
        public bool HasNewRate { get; private set; }

        public int Read(Span<float> buffer)
        {
            var total = 0;
            while (total < buffer.Length && !hasEnded)
            {
                var read = ReadTrack(buffer[total..]);
                if (read > 0)
                {
                    total += read;
                    frames += read / 2;
                    if (!hasAudio)
                        player.failed.Clear();
                    hasAudio = true;
                    continue;
                }
                MoveOn();
            }
            return total;
        }

        private int ReadTrack(Span<float> buffer)
        {
            try
            {
                return player.reader!.Read(buffer);
            }
            catch (Exception ex)
            {
                player.readerTrack!.Error = AudioFiles.Explain(ex);
                player.failed.Add(player.readerTrack);
                return 0;
            }
        }

        private void MoveOn()
        {
            var ended = player.readerTrack!;
            // An empty track that loops would go round for ever.
            if (!hasAudio)
                player.failed.Add(ended);
            if (!player.OpenNext(ended, player.failed.Contains(ended)))
            {
                hasEnded = true;
                return;
            }
            hasAudio = false;
            if (player.reader!.SampleRate != WaveFormat.SampleRate)
            {
                hasEnded = HasNewRate = true;
                return;
            }
            lock (player.gate)
            {
                if (player.version == player.decodingVersion)
                    player.markers.Add(new Marker(start + frames * player.WaveFormat.SampleRate / WaveFormat.SampleRate, player.readerTrack, TimeSpan.Zero));
            }
        }
    }
}
