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
            copy.Load(pattern.ToArray());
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

    private double FramesPerBar => machine.WaveFormat.SampleRate * 60 / machine.Tempo * 4;

    /// <summary>
    /// Writes one bar of the selected pattern that can be looped without a gap: it starts with
    /// whatever was still ringing at the end.
    /// </summary>
    public void SaveWavLoop(string path)
    {
        var leadIn = (int)Math.Ceiling(LoopLeadInSeconds * machine.WaveFormat.SampleRate / FramesPerBar);
        machine.SelectedPattern = selected;
        machine.Play();
        Read(StartOfBar(leadIn) + machine.LatencyFrames);
        using var writer = CreateWav(path);
        Write(writer, Read(StartOfBar(leadIn + 1) - StartOfBar(leadIn)));
    }

    /// <summary>Writes every pattern that has any hits, one after another, and lets the end ring out.</summary>
    public void SaveWavSong(string path)
    {
        var bars = UsedPatterns;
        // Lets the effects slide to their settings before the first hit.
        Read(SettleSeconds * machine.WaveFormat.SampleRate);
        using var writer = CreateWav(path);
        // The limiter delays the sound, so leave out the start of what comes from it.
        var late = machine.LatencyFrames;
        machine.Play();
        for (var bar = 0; bar < bars.Count; bar++)
        {
            machine.SelectedPattern = bars[bar];
            var audio = Read(StartOfBar(bar + 1) - StartOfBar(bar));
            Write(writer, bar == 0 ? audio[(late * 2)..] : audio);
        }
        machine.Stop();
        var rate = machine.WaveFormat.SampleRate;
        for (var i = 0; i < LongestTailSeconds; i++)
        {
            var tail = Read(rate);
            var length = Array.FindLastIndex(tail, x => Math.Abs(x) > TailEnds) + 1;
            // Always as long as the bars, even if there is nothing to ring.
            Write(writer, tail[..Math.Max((length + 1) / 2 * 2, i == 0 ? late * 2 : 0)]);
            // A gap between echoes could be silent, so look for a whole second of it.
            if (length == 0)
                break;
        }
    }

    public void SaveMidiLoop(string path) => SaveMidi(path, [selected]);

    /// <summary>Writes every pattern that has any hits, one after another.</summary>
    public void SaveMidiSong(string path) => SaveMidi(path, UsedPatterns);

    private void SaveMidi(string path, IReadOnlyList<int> bars)
    {
        var step = MusicalTime.TicksPerDivision(16);
        var barTicks = step * DrumPattern.Steps;
        var file = new MidiEventCollection(0, MusicalTime.CanonicalPpq);
        var track = file.AddTrack();
        track.Add(new TempoEvent((int)Math.Round(60_000_000 / machine.Tempo), 0));
        track.Add(new TimeSignatureEvent(0, 4, 2, 24, 8));
        var anySoloed = machine.Pads.Any(p => p.IsSoloed);
        for (var bar = 0; bar < bars.Count; bar++)
        {
            for (var i = 0; i < DrumPattern.Pads * DrumPattern.Steps; i++)
            {
                var pad = machine.Pads[i / DrumPattern.Steps];
                var position = i % DrumPattern.Steps;
                var velocity = machine.Patterns[bars[bar]][pad.Number - 1, position];
                // Leave out what can't be heard, as the WAV file does.
                if (velocity == 0 || (anySoloed ? !pad.IsSoloed : pad.IsMuted))
                    continue;
                var start = bar * barTicks + position * step + (position % 2 == 1 ? (long)(machine.Swing * step) : 0);
                var end = Math.Min(start + step / 2, (bar + 1) * barTicks);
                var note = new NoteOnEvent(start, DrumChannel, pad.Note, velocity, (int)(end - start));
                track.Add(note);
                track.Add(note.OffEvent!);
            }
        }
        // Ending exactly on the bar makes it loop properly in other programs.
        track.Add(new MetaEvent(MetaEventType.EndTrack, 0, bars.Count * barTicks));
        MidiFile.Export(path, file);
    }

    private int StartOfBar(int bar) => (int)Math.Ceiling(bar * FramesPerBar - 1e-6);

    private float[] Read(int frames)
    {
        var audio = new float[frames * 2];
        machine.Read(audio);
        return audio;
    }

    private WaveFileWriter CreateWav(string path) => new(path, new WaveFormat(machine.WaveFormat.SampleRate, 24, 2));

    private static void Write(WaveFileWriter writer, float[] audio) => writer.WriteSamples(audio, 0, audio.Length);
}
