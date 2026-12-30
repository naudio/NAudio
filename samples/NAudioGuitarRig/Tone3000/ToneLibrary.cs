using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioGuitarRig.Tone3000;

/// <summary>
/// The tones the user has downloaded. Each has a folder with its details, its picture and
/// the models that were chosen. File names are made from ID numbers, never from titles.
/// </summary>
public sealed class ToneLibrary
{
    private readonly string folder;

    public ToneLibrary(string folder)
    {
        this.folder = folder;
    }

    public string PathOf(Tone tone, ToneModel model) =>
        Path.Combine(FolderOf(tone), $"{model.Id}{(tone.IsImpulseResponse ? ".wav" : ".nam")}");

    public string ImagePathOf(Tone tone) => Path.Combine(FolderOf(tone), "picture");

    public string AvatarPathOf(Tone tone) => Path.Combine(FolderOf(tone), "creator");

    public bool Has(Tone tone, ToneModel model) => File.Exists(PathOf(tone, model));

    /// <summary>Finds every tone with at least one downloaded model. Folders that can't be read are skipped.</summary>
    public IReadOnlyList<TonePack> Load()
    {
        var packs = new List<TonePack>();
        if (!Directory.Exists(folder))
            return packs;
        foreach (var details in Directory.EnumerateFiles(folder, "tone.json", SearchOption.AllDirectories).Order())
        {
            try
            {
                if (JsonSerializer.Deserialize<TonePack>(File.ReadAllText(details)) is { Tone: not null, Models: not null } pack
                    && pack.Models.Any(model => Has(pack.Tone, model)))
                    packs.Add(pack);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // The model files are still there, so choosing the tone again repairs it.
            }
        }
        return packs;
    }

    public void SaveDetails(TonePack pack) => SaveFile(Path.Combine(FolderOf(pack.Tone), "tone.json"), JsonSerializer.SerializeToUtf8Bytes(pack));

    public int CountModels(TonePack pack) => pack.Models.Count(model => Has(pack.Tone, model));

    /// <summary>
    /// Deletes a tone and all of its models. Only files that the library made are deleted, so
    /// anything else that the user has put in the folder is kept.
    /// </summary>
    public void Delete(TonePack pack)
    {
        var toneFolder = FolderOf(pack.Tone);
        if (!Directory.Exists(toneFolder))
            return;
        // The details go last, so that a tone which can't be fully deleted is still listed.
        foreach (var model in pack.Models)
            File.Delete(PathOf(pack.Tone, model));
        File.Delete(ImagePathOf(pack.Tone));
        File.Delete(AvatarPathOf(pack.Tone));
        File.Delete(Path.Combine(toneFolder, "tone.json"));
        if (!Directory.EnumerateFileSystemEntries(toneFolder).Any())
            Directory.Delete(toneFolder);
    }

    /// <summary>Writes a copy first, so that a file is never left half finished.</summary>
    public static void SaveFile(string path, byte[] contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, contents);
        File.Move(temporary, path, overwrite: true);
    }

    private string FolderOf(Tone tone) => Path.Combine(folder, tone.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
