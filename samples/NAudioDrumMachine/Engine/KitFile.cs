using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioDrumMachine.Engine;

/// <summary>A kit saved as a JSON file, with the settings of the pads and the paths of their sounds.</summary>
public sealed class KitFile
{
    public const string Extension = ".drumkit";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly IReadOnlyList<(PadSettings Settings, DrumSound? Sound)> pads;

    private KitFile(IReadOnlyList<(PadSettings, DrumSound?)> pads, IReadOnlyList<string> missing)
    {
        this.pads = pads;
        Missing = missing;
    }

    /// <summary>The files that couldn't be loaded. Their pads get the built-in sound.</summary>
    public IReadOnlyList<string> Missing { get; }

    /// <summary>Changes the pads to match. Muting and soloing are part of the mix, so they stay as they are.</summary>
    public void ApplyTo(IReadOnlyList<DrumPad> destination)
    {
        foreach (var (pad, (settings, sound)) in destination.Zip(pads))
        {
            (settings with { IsMuted = pad.IsMuted, IsSoloed = pad.IsSoloed }).ApplyTo(pad);
            pad.Sound = sound ?? pad.DefaultSound;
        }
    }

    public static void Save(string path, IReadOnlyList<DrumPad> pads)
    {
        var settings = pads.Select(p => PadSettings.Capture(p) with { IsMuted = false, IsSoloed = false }).ToArray();
        File.WriteAllText(path, JsonSerializer.Serialize(new KitSettings(settings), Options));
    }

    /// <summary>Reads a kit and its sounds. Nothing changes until <see cref="ApplyTo"/>.</summary>
    public static KitFile Load(string path)
    {
        var settings = Read(path);
        if (settings is not { Pads.Count: DrumPattern.Pads } || settings.Pads.Any(p => p == null))
            throw new InvalidDataException("This is not a drum kit.");
        var missing = new List<string>();
        return new KitFile([.. settings.Pads.Select(p => (p, p.LoadSound(missing)))], missing);
    }

    private static KitSettings? Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<KitSettings>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record KitSettings(IReadOnlyList<PadSettings> Pads);
}
