using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioGuitarRig.Engine;

/// <summary>A pedal's settings.</summary>
public sealed record PedalState(string Name, bool IsOn, IReadOnlyDictionary<string, float>? Knobs = null)
{
    /// <summary>Whether a pedal has these settings. Knobs that weren't saved should be at their defaults.</summary>
    public bool Matches(RigPedal pedal) => pedal.Name == Name && pedal.IsOn == IsOn && pedal.Parameters.All(knob =>
    {
        var saved = Knobs != null && Knobs.TryGetValue(knob.Name, out var value) ? value : knob.DefaultValue;
        return Math.Abs(knob.Value - saved) <= 0.001f * (knob.Maximum - knob.Minimum); // allows for rounding
    });
}

/// <summary>
/// A whole sound: the pedals in order, the amp with its tone controls, and the cabinet. The input and master
/// volumes aren't included, as they suit the guitar and the room rather than the sound.
/// Amps and cabinets are stored as their <see cref="RigFile.Key"/>.
/// <paramref name="AmpTone"/> is null in presets saved before the amp had tone controls.
/// </summary>
public sealed record RigPreset(string Name, IReadOnlyList<PedalState> BeforeAmp, IReadOnlyList<PedalState> AfterAmp, string Amp, string Cabinet,
    PedalState? AmpTone = null)
{
    private static readonly PedalState FlatTone = new(PedalCatalog.AmpToneName, true);

    /// <summary>The tone controls to use, which are flat if none were saved.</summary>
    public PedalState GetAmpTone() => AmpTone ?? FlatTone;

    /// <summary>The presets that come with the sample. The first is the starting point.</summary>
    public static IReadOnlyList<RigPreset> BuiltIn { get; } =
    [
        new("Clean Slate",
            [Off("Jade Drive")],
            [Off("Blue Echo"), On("Violet Hall")],
            "Crystal Clean", "American speaker"),
        new("Glass Chorus",
            [On("Silver Press", ("Level", 8f))],
            [On("Aqua Chorus", (PedalCatalog.StereoName, 1f)), On("Blue Echo", ("Mix", 1.5f)), On("Violet Hall", ("Decay", 2.6f), ("Mix", 2.5f))],
            "Crystal Clean", "American speaker"),
        new("Funk Phase",
            [On("Silver Press", ("Sustain", 6f), ("Attack", 15f), ("Level", 7.5f)), On("Amber Phase")],
            [On("Violet Hall", ("Decay", 0.8f), ("Mix", 1.2f))],
            "Crystal Clean", "American speaker"),
        new("Tremolo Bar",
            [Off("Jade Drive", ("Drive", 2f))],
            [On("Crimson Trem"), On("Mint Spring", ("Mix", 3f))],
            "American Breakup", "American speaker"),
        new("Blues Push",
            [On("Jade Drive", ("Drive", 3f), ("Level", 7f))],
            [On("Rust Tape", ("Time", 115f), ("Repeats", 0.5f), ("Mix", 2.2f)), On("Mint Spring", ("Mix", 1.8f))],
            "American Breakup", "British speaker"),
        new("Edge Lift",
            [On("Golden Steed", ("Gain", 2.5f), ("Output", 6.5f))],
            [On("Blue Echo", ("Time", 340f), ("Mix", 1.5f)), On("Violet Hall", ("Mix", 1.8f))],
            "American Breakup", "American speaker"),
        new("Garage Snarl",
            [On("Black Rodent", ("Distortion", 6f))],
            [On("White Lines", ("400", -3f), ("1.6k", 3f)), On("Moss Room")],
            "Crystal Clean", "British speaker"),
        new("Rockabilly",
            [On("Silver Press", ("Sustain", 3f))],
            [On("Rust Tape", ("Time", 115f), ("Repeats", 0.5f), ("Mix", 4f)), On("Mint Spring", ("Mix", 2f))],
            "American Breakup", "American speaker"),
        new("Tape Dreams",
            [On("Silver Press", ("Level", 7f)), On("Golden Steed", ("Gain", 2f), ("Output", 7f))],
            [On("Aqua Chorus", ("Mix", 3f), (PedalCatalog.StereoName, 1f)), On("Rust Tape", ("Time", 480f), ("Repeats", 5f), ("Mix", 3.2f)), On("Pearl Plate", ("Mix", 3f))],
            "Crystal Clean", "American speaker"),
        new("Lead Stack",
            [On("Jade Drive", ("Drive", 1f), ("Level", 7f))],
            [On("Blue Echo", ("Time", 420f), ("Mix", 2.2f)), On("Violet Hall", ("Mix", 1.8f))],
            "Modern High Gain", "British speaker"),
    ];

    private static PedalState On(string name, params (string Knob, float Value)[] knobs) =>
        new(name, true, knobs.ToDictionary(k => k.Knob, k => k.Value));

    private static PedalState Off(string name, params (string Knob, float Value)[] knobs) =>
        On(name, knobs) with { IsOn = false };
}

/// <summary>
/// The user's own presets, in one JSON file. Every change reads the file first, so a file
/// that can't be read is never overwritten.
/// </summary>
public sealed class PresetStore
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string path;

    public PresetStore(string path)
    {
        this.path = path;
    }

    /// <summary>Reads the presets. A damaged file is renamed out of the way, not deleted.</summary>
    public List<RigPreset> Load()
    {
        if (!File.Exists(path))
            return [];
        try
        {
            var presets = JsonSerializer.Deserialize<List<RigPreset?>>(File.ReadAllText(path)) ?? [];
            return [.. presets.OfType<RigPreset>().Where(p => !string.IsNullOrWhiteSpace(p.Name))];
        }
        catch (JsonException)
        {
            File.Move(path, $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
            return [];
        }
    }

    /// <summary>Adds a preset, replacing any with the same name.</summary>
    public void Save(RigPreset preset) => Change(presets =>
    {
        var index = presets.FindIndex(p => SameName(p.Name, preset.Name));
        if (index < 0)
            presets.Add(preset);
        else
            presets[index] = preset;
    });

    public void Delete(string name) => Change(presets => presets.RemoveAll(p => SameName(p.Name, name)));

    public static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    private void Change(Action<List<RigPreset>> change)
    {
        var presets = Load();
        change(presets);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write a copy first, so a crash half way through can't lose the presets.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(presets, Indented));
        File.Move(temporary, path, overwrite: true);
    }
}
