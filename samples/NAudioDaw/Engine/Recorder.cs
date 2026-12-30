using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>What is being recorded on a track. This is enough to make a clip of it, even after a crash.</summary>
/// <param name="Track">The track.</param>
/// <param name="TrackName">In case the track has gone by the time that it ends.</param>
/// <param name="File">Relative to the project's folder.</param>
/// <param name="Start">Where the clip starts on the timeline.</param>
/// <param name="Offset">Where the clip starts in the file. Before that is the count-in, and what arrived late.</param>
public sealed record Take(Guid Track, string TrackName, string File, long Start, long Offset)
{
    /// <summary>Makes the clip, or null if it ended before it had really begun.</summary>
    /// <param name="frames">The length of the file.</param>
    public Clip? ToClip(long frames) =>
        frames <= Offset ? null : new Clip(File, frames) { Start = Start, Offset = Offset, Length = frames - Offset };
}

/// <summary>
/// Records some tracks into the project's folder. The audio thread leaves samples in memory, and a
/// thread of this one's own writes them to disk.
/// </summary>
public sealed class Recorder : IDisposable
{
    private const string NotesName = "recording.json";
    private const int BufferSeconds = 10;
    private const int PollMilliseconds = 20;
    private const int FlushMilliseconds = 1000;

    private readonly string notesPath;
    private readonly List<TakeWriter> writers = [];
    private readonly Thread diskThread;
    private readonly ManualResetEventSlim finishing = new();

    /// <summary>Creates the files. Recording starts when the transport does.</summary>
    /// <param name="folder">The project's folder.</param>
    /// <param name="sampleRate">The project's sample rate.</param>
    /// <param name="tracks">The tracks to record, and their inputs.</param>
    /// <param name="start">Where the clips should start on the timeline.</param>
    /// <param name="countIn">How many frames before that the transport will start.</param>
    /// <param name="latency">How late the sound arrives compared with what it was played along to.</param>
    public Recorder(string folder, int sampleRate, IEnumerable<(Track Track, InputRoute Input)> tracks, long start, long countIn, long latency)
    {
        notesPath = Path.Combine(folder, NotesName);
        // Everything arrives late, so that much more has to be skipped at the start of the file.
        var offset = countIn + latency;
        if (offset < 0)
            (start, offset) = (start - offset, 0);
        try
        {
            foreach (var (track, input) in tracks)
            {
                var path = AudioImporter.MakeUnique(Path.Combine(folder, ProjectFile.AudioFolder), MakeFileName(track.Name));
                var take = new Take(track.Id, track.Name, Path.GetRelativePath(folder, path), start, offset);
                writers.Add(new TakeWriter(take, path, sampleRate, input));
            }
            File.WriteAllText(notesPath, JsonSerializer.Serialize(Takes));
        }
        catch
        {
            foreach (var writer in writers)
                writer.Abandon();
            throw;
        }
        diskThread = new Thread(WriteToDisk) { IsBackground = true, Name = "DAW recorder" };
        diskThread.Start();
    }

    public IEnumerable<Take> Takes => writers.Select(w => w.Take);

    /// <summary>What went wrong, if the files couldn't be written.</summary>
    public string? Problem { get; private set; }

    /// <summary>How much was replaced by silence because the disk was too slow, in frames.</summary>
    public long LostFrames => writers.Max(w => w.LostFrames);

    /// <summary>The clips so far, with a way to find their peaks.</summary>
    public IEnumerable<(Guid Track, Clip Clip, Func<long, long, Peak> FindPeak)> GetProgress() =>
        from writer in writers
        let clip = writer.Take.ToClip(writer.Peaks.Frames)
        where clip != null
        select (writer.Take.Track, clip, (Func<long, long, Peak>)writer.Peaks.Find);

    /// <summary>Called on the audio thread.</summary>
    public void Write(float[][] inputs, RunningPart part)
    {
        foreach (var writer in writers)
            writer.Write(inputs, part);
    }

    /// <summary>Closes the files. The audio thread should have stopped using this.</summary>
    /// <returns>The takes that have anything in them, as clips.</returns>
    public IReadOnlyList<(Take Take, Clip Clip)> Finish()
    {
        finishing.Set();
        diskThread.Join();
        var clips = new List<(Take, Clip)>();
        foreach (var writer in writers)
        {
            if (writer.Close() is { } clip)
                clips.Add((writer.Take, clip));
        }
        return clips;
    }

    public void Dispose()
    {
        Finish();
        finishing.Dispose();
    }

    /// <summary>Call this once the clips are in the project.</summary>
    public static void ForgetNotes(string folder) => File.Delete(Path.Combine(folder, NotesName));

    /// <summary>Finds what was being recorded when the app crashed.</summary>
    public static IReadOnlyList<(Take Take, Clip Clip)> FindInterrupted(string folder, int sampleRate)
    {
        var clips = new List<(Take, Clip)>();
        try
        {
            var path = Path.Combine(folder, NotesName);
            if (!File.Exists(path))
                return [];
            foreach (var take in JsonSerializer.Deserialize<Take[]>(File.ReadAllText(path)) ?? [])
            {
                if (take is { File: not null, TrackName: not null, Start: >= 0, Offset: >= 0 }
                    && AudioSource.CountFrames(Path.Combine(folder, take.File), sampleRate) is { } frames && take.ToClip(frames) is { } clip)
                    clips.Add((take, clip));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidDataException or ArgumentException)
        {
            // It is only a bonus, so it mustn't stop the project from opening.
        }
        return clips;
    }

    private static string MakeFileName(string name)
    {
        var cleaned = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
        return cleaned.Length == 0 ? "Recording" : cleaned[..Math.Min(cleaned.Length, 60)];
    }

    private void WriteToDisk()
    {
        var flushed = Environment.TickCount64;
        try
        {
            while (!finishing.Wait(PollMilliseconds))
            {
                foreach (var writer in writers)
                    writer.Drain();
                if (Environment.TickCount64 - flushed < FlushMilliseconds)
                    continue;
                // Brings the header up to date, so that the file can be read after a crash.
                foreach (var writer in writers)
                    writer.Flush();
                flushed = Environment.TickCount64;
            }
            foreach (var writer in writers)
                writer.Drain();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = ex.Message;
        }
    }

    /// <summary>One file, and the memory between the audio thread and the disk.</summary>
    private sealed class TakeWriter : IDisposable
    {
        private readonly string path;
        private readonly InputRoute input;
        private readonly int channels;
        private readonly float[] ring;
        private readonly WaveFileWriter file;
        private long written; // by the audio thread, in samples
        private long read;
        private long silence; // owed to the file, in frames
        private long lost;

        public TakeWriter(Take take, string path, int sampleRate, InputRoute input)
        {
            Take = take;
            this.path = path;
            this.input = input;
            channels = input.Left == input.Right ? 1 : 2;
            ring = new float[sampleRate * channels * BufferSeconds];
            Peaks = new GrowingPeaks(channels);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Four gigabytes is only three hours of stereo.
            file = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels), new WaveFileWriterOptions { EnableRf64 = true });
        }

        public Take Take { get; }

        public GrowingPeaks Peaks { get; }

        public long LostFrames => Volatile.Read(ref lost);

        public void Write(float[][] inputs, RunningPart part)
        {
            var space = (ring.Length - (written - Volatile.Read(ref read))) / channels;
            var at = written;
            // A little at a time, as there could be a lot of it and this thread can't take long.
            var pay = Math.Min(Math.Min(silence, space), part.Frames * 8L);
            for (var i = 0; i < pay * channels; i++)
                ring[at++ % ring.Length] = 0f;
            silence -= pay;
            // What doesn't fit is made up with silence later, so that the rest stays in time.
            if (silence > 0 || space - pay < part.Frames)
            {
                Volatile.Write(ref written, at);
                silence += part.Frames;
                Volatile.Write(ref lost, lost + part.Frames);
                return;
            }
            for (var i = part.Offset; i < part.Offset + part.Frames; i++)
            {
                ring[at++ % ring.Length] = inputs[input.Left][i];
                if (channels == 2)
                    ring[at++ % ring.Length] = inputs[input.Right][i];
            }
            Volatile.Write(ref written, at);
        }

        public void Drain()
        {
            var end = Volatile.Read(ref written);
            while (read < end)
            {
                var from = (int)(read % ring.Length);
                var count = (int)Math.Min(end - read, ring.Length - from);
                file.WriteSamples(ring, from, count);
                Peaks.Add(ring.AsSpan(from, count));
                Volatile.Write(ref read, read + count);
            }
        }

        public void Flush() => file.Flush();

        /// <summary>Makes a clip of it, or deletes the file if it is too short to be one.</summary>
        public Clip? Close()
        {
            var clip = Take.ToClip(Peaks.Frames);
            try
            {
                Dispose();
                if (clip == null)
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The disk thread has already reported what is wrong with the disk.
            }
            return clip;
        }

        public void Abandon()
        {
            Dispose();
            File.Delete(path);
        }

        public void Dispose() => file.Dispose();
    }
}
