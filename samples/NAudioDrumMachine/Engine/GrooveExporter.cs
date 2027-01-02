using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Midi;
using NAudio.Sequencing;
using NAudio.Wave;

namespace NAudioDrumMachine.Engine;

/// <summary>
/// Saves patterns as WAV or MIDI files. It takes a copy of the drum machine to begin with, so the
/// original can go on playing and being changed. Use a new one for each file.
/// </summary>
public sealed class GrooveExporter
{
    /// <summary>General MIDI's channel for drums.</summary>
    private const int DrumChannel = 10;

    /// <summary>Long enough for the reverb and echoes of one time round to be part of the next.</summary>
    private const double LoopLeadInSeconds = 12;
    private const int SettleSeconds = 3;
    private const double LongestTailSeconds = 30;
    private const float TailEnds = 0.0001f; // -80 dB

    private readonly DrumMachine machine;
    private readonly int selected;

    public GrooveExporter(DrumMachine original)
    {
        machine = new DrumMachine([.. original.Pads.Select(Copy)], original.WaveFormat.SampleRate);
        // The volume knob is for listening, so it doesn't change the file.
        (DrumSession.Capture(original, null) with { VolumeDb = 0 }).ApplyMixTo(machine);
        foreach (var (copy, pattern) in machine.Patterns.Zip(original.Patterns))
            copy.CopyFrom(pattern);
        selected = original.SelectedPattern;

        static DrumPad Copy(DrumPad pad)
        {
            var copy = new DrumPad(pad.Number, pad.Note, pad.Sound);
            PadSettings.Capture(pad).ApplyTo(copy);
            return copy;
        }
    }

    /// <summary>The patterns that have any hits.</summary>
    public IReadOnlyList<int> UsedPatterns => [.. Enumerable.Range(0, DrumMachine.PatternCount).Where(i => !machine.Patterns[i].IsEmpty)];

    private double FramesPerStep => machine.WaveFormat.SampleRate * 60 / machine.Tempo / 4;

    /// <summary>
    /// Writes the selected pattern once, so that it can be looped without a gap: it starts with
    /// whatever was still ringing at the end.
    /// </summary>
    public void SaveWavLoop(string path)
    {
        var length = machine.Patterns[selected].Length;
        var leadIn = (int)Math.Ceiling(LoopLeadInSeconds * machine.WaveFormat.SampleRate / (FramesPerStep * length)) * length;
        machine.SelectedPattern = selected;
        machine.Play();
        Read(StartOfStep(leadIn) + machine.LatencyFrames);
        using var writer = CreateWav(path);
        Write(writer, Read(StartOfStep(leadIn + length) - StartOfStep(leadIn)));
    }

    /// <summary>Writes every pattern that has any hits, one after another, and lets the end ring out.</summary>
    public void SaveWavSong(string path)
    {
        var patterns = UsedPatterns;
        // Lets the effects slide to their settings before the first hit.
        Read(SettleSeconds * machine.WaveFormat.SampleRate);
        using var writer = CreateWav(path);
        // The limiter delays the sound, so leave out the start of what comes from it.
        var late = machine.LatencyFrames;
        machine.Play();
        var start = 0;
        foreach (var pattern in patterns)
        {
            machine.SelectedPattern = pattern;
            var end = start + machine.Patterns[pattern].Length;
            var audio = Read(StartOfStep(end) - StartOfStep(start));
            Write(writer, start == 0 ? audio[(late * 2)..] : audio);
            start = end;
        }
        machine.Stop();
        var rate = machine.WaveFormat.SampleRate;
        for (var i = 0; i < LongestTailSeconds; i++)
        {
            var tail = Read(rate);
            var length = Array.FindLastIndex(tail, x => Math.Abs(x) > TailEnds) + 1;
            // Always as long as the patterns, even if there is nothing to ring.
            Write(writer, tail[..Math.Max((length + 1) / 2 * 2, i == 0 ? late * 2 : 0)]);
            // A gap between echoes could be silent, so look for a whole second of it.
            if (length == 0)
                break;
        }
    }

    public void SaveMidiLoop(string path) => SaveMidi(path, [selected]);

    /// <summary>Writes every pattern that has any hits, one after another.</summary>
    public void SaveMidiSong(string path) => SaveMidi(path, UsedPatterns);

    private void SaveMidi(string path, IReadOnlyList<int> patterns)
    {
        var step = MusicalTime.TicksPerDivision(16);
        var file = new MidiEventCollection(0, MusicalTime.CanonicalPpq);
        var track = file.AddTrack();
        track.Add(new TempoEvent((int)Math.Round(60_000_000 / machine.Tempo), 0));
        var anySoloed = machine.Pads.Any(p => p.IsSoloed);
        var patternStart = 0L;
        var lastLength = 0;
        foreach (var index in patterns)
        {
            var pattern = machine.Patterns[index];
            var patternEnd = patternStart + pattern.Length * step;
            if (pattern.Length != lastLength)
                track.Add(MakeTimeSignature(patternStart, pattern.Length));
            lastLength = pattern.Length;
            for (var i = 0; i < DrumPattern.Pads * DrumPattern.Steps; i++)
            {
                var pad = machine.Pads[i / DrumPattern.Steps];
                var position = i % DrumPattern.Steps;
                var velocity = pattern[pad.Number - 1, position];
                // Leave out what can't be heard, as the WAV file does.
                if (velocity == 0 || position >= pattern.Length || (anySoloed ? !pad.IsSoloed : pad.IsMuted))
                    continue;
                var start = patternStart + position * step + (position % 2 == 1 ? (long)(machine.Swing * step) : 0);
                var end = Math.Min(start + step / 2, patternEnd);
                var note = new NoteOnEvent(start, DrumChannel, pad.Note, velocity, (int)(end - start));
                track.Add(note);
                track.Add(note.OffEvent!);
            }
            patternStart = patternEnd;
        }
        // Ending exactly with the pattern makes it loop properly in other programs.
        track.Add(new MetaEvent(MetaEventType.EndTrack, 0, patternStart));
        MidiFile.Export(path, file);
    }

    /// <summary>
    /// Makes one bar of a pattern. Its length doesn't say how it is counted, so this is a guess: twelve steps are more
    /// likely to be 6/8 than 3/4.
    /// </summary>
    private static TimeSignatureEvent MakeTimeSignature(long time, int steps)
    {
        const int clocksPerStep = 6;
        // The bottom number is given as a power of two.
        var (beats, power, clocks) = steps switch
        {
            6 or 12 => (steps / 2, 3, clocksPerStep * 6),
            _ when steps % 4 == 0 => (steps / 4, 2, clocksPerStep * 4),
            _ when steps % 2 == 0 => (steps / 2, 3, clocksPerStep * 2),
            _ => (steps, 4, clocksPerStep),
        };
        return new TimeSignatureEvent(time, beats, power, clocks, 8);
    }

    private int StartOfStep(int step) => (int)Math.Ceiling(step * FramesPerStep - 1e-6);

    private float[] Read(int frames)
    {
        var audio = new float[frames * 2];
        machine.Read(audio);
        return audio;
    }

    private WaveFileWriter CreateWav(string path) => new(path, new WaveFormat(machine.WaveFormat.SampleRate, 24, 2));

    private static void Write(WaveFileWriter writer, float[] audio) => writer.WriteSamples(audio, 0, audio.Length);
}
