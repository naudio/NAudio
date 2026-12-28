using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Effects;
using NAudio.Nam;
using NAudioGuitarRig.Tone3000;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// An amp capture or cabinet IR on disk. <paramref name="TrimDb"/> evens out the level
/// where a capture's own loudness figure isn't enough: driven amps compress, so they
/// come out much louder than clean ones when playing softly.
/// <paramref name="Description"/> replaces the one made from the capture's metadata.
/// <paramref name="Pack"/> is where the file came from, if that was TONE3000.
/// </summary>
public sealed record RigFile(string Label, string Path, double TrimDb = 0, string? Description = null, TonePack? Pack = null)
{
    /// <summary>
    /// What presets store. Files that come with the sample go by their label, so that
    /// presets still work if the sample is moved.
    /// </summary>
    public string Key => Path.Length == 0 || Path.StartsWith(AmpCatalog.AssetFolder, StringComparison.OrdinalIgnoreCase) ? Label : Path;
}

/// <summary>A loaded amp, with the gain that brings it to a similar loudness to the others.</summary>
public sealed record LoadedAmp(NamEffect Effect, float Gain, string Description, bool IncludesCabinet);

/// <summary>The captures and cabinets that come with the sample, and loaders for any others.</summary>
public static class AmpCatalog
{
    private const double TargetLoudnessDb = -18;

    public static string AssetFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Assets");

    /// <summary>The first amp is the default: a very clean one, so pedals do the colouring.</summary>
    public static IReadOnlyList<RigFile> Amps { get; } =
    [
        new("Crystal Clean", Asset("Amps", "jc.nam"), 0, "Roland JC-120, captured by TONE3000"),
        new("American Breakup", Asset("Amps", "deluxe-a2.nam"), -7, "Fender Deluxe Reverb, captured by TONE3000"),
        new("Modern High Gain", Asset("Amps", "obsidian.nam"), -11, "Omega Ampworks Obsidian, captured by Steven Atkinson"),
    ];

    public static IReadOnlyList<RigFile> Cabinets { get; } =
    [
        new("American speaker", Asset("Cabs", "eminence.wav")),
        new("British speaker", Asset("Cabs", "celestion.wav")),
    ];

    public static string DemoRecording { get; } = Asset("DI", "jazz-hop.wav");

    public static string SpringReverb { get; } = Asset("Reverbs", "spring.wav");

    public static string PlateReverb { get; } = Asset("Reverbs", "plate.wav");

    public static LoadedAmp LoadAmp(RigFile file)
    {
        var path = file.Path;
        var model = NamModel.Load(path);
        var metadata = model.Metadata;
        var gainDb = file.TrimDb;
        if (metadata.Loudness is { } loudness)
            gainDb += Math.Clamp(TargetLoudnessDb - loudness, -24, 24);
        var gain = (float)Math.Pow(10, gainDb / 20);
        var name = $"{metadata.GearMake} {metadata.GearModel}".Trim();
        // TONE3000 writes this placeholder when the gear wasn't filled in.
        if (name.Length == 0 || name.Contains("T3K-Null", StringComparison.Ordinal))
            name = string.IsNullOrWhiteSpace(metadata.Name) ? Path.GetFileNameWithoutExtension(path) : metadata.Name;
        if (!string.IsNullOrWhiteSpace(metadata.ModeledBy))
            name += $", captured by {metadata.ModeledBy}";
        return new LoadedAmp(new NamEffect(model), gain, file.Description ?? name, IncludesCabinet());

        // What the creator chose on TONE3000 is more reliable than the file, where it is often missing.
        bool IncludesCabinet() => file.Pack?.Tone.Gear switch
        {
            "amp-cab" => true,
            "amp" => false,
            _ => metadata.GearType is "amp_cab" or "amp_pedal_cab",
        };
    }

    public static CabinetEffect LoadCabinet(string path)
    {
        var cabinet = new CabinetEffect();
        cabinet.LoadImpulseResponse(path);
        return cabinet;
    }

    private static string Asset(string folder, string file) => Path.Combine(AssetFolder, folder, file);
}
