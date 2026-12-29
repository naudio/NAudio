using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioDrumMachine.Engine;

/// <summary>One pad in a <see cref="DrumSession"/>. <paramref name="File"/> is null for the built-in sound.</summary>
public sealed record PadSettings(string? File, float Pitch, float Attack, float Decay, float LowCut, float HighCut,
    float Level, float Pan, int ChokeGroup, float ReverbSend = 0f, float DelaySend = 0f, bool IsMuted = false, bool IsSoloed = false);

/// <summary>Everything the app remembers between runs.</summary>
public sealed record DrumSession(double Tempo, double Swing, float VolumeDb, string? MidiInput,
    IReadOnlyList<PadSettings> Pads, byte[] Pattern, IReadOnlyDictionary<string, EffectState>? Effects = null)
{
    public static DrumSession Capture(DrumMachine machine, string? midiInput)
    {
        var pattern = new byte[DrumPattern.Pads * DrumPattern.Steps];
        for (var i = 0; i < pattern.Length; i++)
            pattern[i] = machine.Pattern[i / DrumPattern.Steps, i % DrumPattern.Steps];
        return new DrumSession(machine.Tempo, machine.Swing, machine.VolumeDb, midiInput,
            [.. machine.Pads.Select(p => new PadSettings(p.Sound.Path, p.PitchSemitones, p.AttackSeconds, p.DecaySeconds,
                p.LowCut, p.HighCut, p.LevelDb, p.Pan, p.ChokeGroup, p.ReverbSend, p.DelaySend, p.IsMuted, p.IsSoloed))], pattern,
            machine.Effects.All.ToDictionary(e => e.Name, e => e.GetState()));
    }

    /// <summary>Sets up a drum machine to match.</summary>
    /// <returns>The files that couldn't be loaded. Their pads keep the built-in sound.</returns>
    public IReadOnlyList<string> ApplyTo(DrumMachine machine)
    {
        machine.Tempo = Tempo;
        machine.Swing = Swing;
        machine.VolumeDb = VolumeDb;
        for (var i = 0; i < Pattern.Length; i++)
            machine.Pattern[i / DrumPattern.Steps, i % DrumPattern.Steps] = Pattern[i];
        foreach (var effect in machine.Effects.All)
        {
            if (Effects?.TryGetValue(effect.Name, out var state) == true)
                effect.SetState(state);
        }
        var missing = new List<string>();
        foreach (var (pad, settings) in machine.Pads.Zip(Pads))
        {
            pad.PitchSemitones = settings.Pitch;
            pad.AttackSeconds = settings.Attack;
            pad.DecaySeconds = settings.Decay;
            pad.LowCut = settings.LowCut;
            pad.HighCut = settings.HighCut;
            pad.LevelDb = settings.Level;
            pad.Pan = settings.Pan;
            pad.ChokeGroup = settings.ChokeGroup;
            pad.ReverbSend = settings.ReverbSend;
            pad.DelaySend = settings.DelaySend;
            pad.IsMuted = settings.IsMuted;
            pad.IsSoloed = settings.IsSoloed;
            if (settings.File == null)
                continue;
            try
            {
                pad.Sound = DrumSound.Load(settings.File);
            }
            catch (Exception)
            {
                // Decoders throw many kinds of exception, and none should stop the app from starting.
                missing.Add(settings.File);
            }
        }
        return missing;
    }

    /// <summary>Reads a session, or gives null if there is none or it can't be read.</summary>
    public static DrumSession? Load(string path)
    {
        try
        {
            var session = JsonSerializer.Deserialize<DrumSession>(File.ReadAllText(path));
            return session is { Pads.Count: DrumPattern.Pads, Pattern.Length: DrumPattern.Pads * DrumPattern.Steps } ? session : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Saves the session. Failing to is not worth stopping the app from closing.</summary>
    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
