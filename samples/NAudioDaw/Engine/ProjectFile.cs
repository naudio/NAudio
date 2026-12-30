using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioDaw.Engine;

/// <summary>
/// Reads and writes projects as JSON. A project has a folder of its own, with this file in it and
/// its recordings in <see cref="AudioFolder"/>.
/// </summary>
public static class ProjectFile
{
    public const string Extension = ".daw";
    public const string AudioFolder = "Audio";

    private const int Version = 1;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static void Save(string path, Project project)
    {
        // Written beside the old one first, so a crash can't leave half a project.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Contents(Version, project), Options));
        File.Move(temporary, path, true);
    }

    public static Project Load(string path)
    {
        Contents? contents;
        try
        {
            contents = JsonSerializer.Deserialize<Contents>(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("This is not a project.", ex);
        }
        if (contents?.Version > Version)
            throw new InvalidDataException("This project was made by a newer version of the app.");
        return contents?.Project is { } project && IsValid(project) ? project : throw new InvalidDataException("This is not a project.");
    }

    /// <summary>The file could hold anything, and the rest of the app relies on these.</summary>
    private static bool IsValid(Project project)
    {
        if (project.SampleRate is < 8000 or > 384000 || project.Tempo is < 20 or > 400 || project.BeatsPerBar is < 1 or > 16 || project.Tracks.IsDefault)
            return false;
        if (project.Tracks.Any(t => t == null || t.Name == null || t.Clips.IsDefault || t.Pan is < -1 or > 1 || t.Input is < 0 or > 1000 || t.Clips.Any(c => c == null) || t.Effects.IsDefault))
            return false;
        var clips = project.Tracks.SelectMany(t => t.Clips).ToArray();
        if (project.Reverb?.Type != EffectCatalog.Reverb || project.Delay?.Type != EffectCatalog.Delay || project.Limiter?.Type != EffectCatalog.Limiter)
            return false;
        var effects = project.Tracks.SelectMany(t => t.Effects).ToArray();
        if (!effects.All(e => e?.Type == EffectCatalog.Plugin
            ? e.Plugin is { Module: not null, ClassId: not null, Name: not null, Vendor: not null }
            : e?.Type != null && e.Plugin == null && EffectCatalog.ForTracks.Contains(e.Type)))
            return false;
        effects = [.. effects, project.Reverb, project.Delay, project.Limiter];
        if (effects.Any(e => e.Settings == null) || !AreUnique(effects.Select(e => e.Id)))
            return false;
        return clips.All(IsValid) && AreUnique(clips.Select(c => c.Id)) && AreUnique(project.Tracks.Select(t => t.Id));
    }

    private static bool IsValid(Clip clip) => !string.IsNullOrEmpty(clip.File)
        && clip is { Start: >= 0, Offset: >= 0, Length: > 0, FadeIn: >= 0, FadeOut: >= 0 }
        && clip.Start <= long.MaxValue / 4 && clip.Length <= clip.FileFrames && clip.Offset <= clip.FileFrames - clip.Length
        && clip.FadeIn <= clip.Length && clip.FadeOut <= clip.Length - clip.FadeIn;

    private static bool AreUnique<T>(IEnumerable<T> ids) => ids.GroupBy(x => x).All(g => g.Count() == 1);

    private sealed record Contents(int Version, Project Project);
}
