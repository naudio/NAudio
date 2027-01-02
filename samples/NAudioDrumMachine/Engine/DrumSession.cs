using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioDrumMachine.Engine;

/// <summary>Everything the app remembers between runs.</summary>
public sealed record DrumSession(double Tempo, double Swing, float VolumeDb, string? MidiInput, IReadOnlyList<PadSettings> Pads,
    IReadOnlyList<byte[]>? Patterns, int SelectedPattern = 0, IReadOnlyDictionary<string, EffectState>? Effects = null, string? KitName = null)
{
    public static DrumSession Capture(DrumMachine machine, string? midiInput, string? kitName = null) =>
        new(machine.Tempo, machine.Swing, machine.VolumeDb, midiInput, [.. machine.Pads.Select(PadSettings.Capture)],
            [.. machine.Patterns.Select(p => p.ToArray())], machine.SelectedPattern,
            machine.Effects.All.ToDictionary(e => e.Name, e => e.GetState()), kitName)
        {
            Lengths = [.. machine.Patterns.Select(p => p.Length)],
        };

    /// <summary>How many steps each pattern has, or null in sessions saved when they all had sixteen.</summary>
    public IReadOnlyList<int>? Lengths { get; init; }

    /// <summary>The only pattern in sessions saved before there were several.</summary>
    public byte[]? Pattern { get; init; }

    /// <summary>Sets up a drum machine to match.</summary>
    /// <returns>The files that couldn't be loaded. Their pads keep the built-in sound.</returns>
    public IReadOnlyList<string> ApplyTo(DrumMachine machine)
    {
        ApplyMixTo(machine);
        foreach (var (pattern, steps) in machine.Patterns.Zip(Patterns ?? [Pattern ?? new byte[DrumPattern.Pads * DrumPattern.Steps]]))
            pattern.Load(steps);
        for (var i = 0; i < machine.Patterns.Count; i++)
            machine.Patterns[i].Length = i < Lengths?.Count ? Lengths[i] : DrumPattern.Steps;
        machine.SelectedPattern = Math.Clamp(SelectedPattern, 0, DrumMachine.PatternCount - 1);

        var missing = new List<string>();
        foreach (var (pad, settings) in machine.Pads.Zip(Pads))
        {
            settings.ApplyTo(pad);
            pad.Sound = settings.LoadSound(missing) ?? pad.DefaultSound;
        }
        return missing;
    }

    /// <summary>Sets the tempo, volume and effects.</summary>
    internal void ApplyMixTo(DrumMachine machine)
    {
        machine.Tempo = Tempo;
        machine.Swing = Swing;
        machine.VolumeDb = VolumeDb;
        foreach (var effect in machine.Effects.All)
        {
            if (Effects?.TryGetValue(effect.Name, out var state) == true)
                effect.SetState(state);
        }
    }

    /// <summary>Reads a session, or gives null if there is none or it can't be read.</summary>
    public static DrumSession? Load(string path)
    {
        try
        {
            var session = JsonSerializer.Deserialize<DrumSession>(File.ReadAllText(path));
            return session is { Pads.Count: DrumPattern.Pads } && (session.Patterns?.All(IsPattern) ?? IsPattern(session.Pattern)) ? session : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }

        static bool IsPattern(byte[]? steps) => steps?.Length == DrumPattern.Pads * DrumPattern.Steps;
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
