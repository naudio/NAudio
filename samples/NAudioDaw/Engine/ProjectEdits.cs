using System;
using System.Collections.Immutable;
using System.Linq;

namespace NAudioDaw.Engine;

/// <summary>The edits that can be made to a project. Each returns a new one, or the same one if there was nothing to do.</summary>
public static class ProjectEdits
{
    public static Project AddTrack(this Project project, Track track) => project with { Tracks = project.Tracks.Add(track) };

    public static Project RemoveTrack(this Project project, Guid track) =>
        project with { Tracks = project.Tracks.RemoveAll(t => t.Id == track) };

    public static Project ChangeTrack(this Project project, Guid track, Func<Track, Track> change)
    {
        var index = project.Tracks.ToList().FindIndex(t => t.Id == track);
        if (index < 0)
            return project;
        var changed = change(project.Tracks[index]);
        return changed == project.Tracks[index] ? project : project with { Tracks = project.Tracks.SetItem(index, changed) };
    }

    public static Project AddClip(this Project project, Guid track, Clip clip) =>
        project.ChangeTrack(track, t => t with { Clips = t.Clips.Add(clip) });

    public static Project RemoveClip(this Project project, Guid clip) => project.ReplaceClip(clip, _ => []);

    public static Clip? FindClip(this Project project, Guid clip) =>
        project.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == clip);

    /// <summary>Moves a clip along the timeline, and on to another track if one is given.</summary>
    public static Project MoveClip(this Project project, Guid clip, long start, Guid? toTrack = null)
    {
        if (project.FindClip(clip) is not { } original)
            return project;
        var moved = original with { Start = Math.Max(0, start) };
        var from = project.Tracks.First(t => t.Clips.Contains(original)).Id;
        if (toTrack is not { } to || to == from || project.Tracks.All(t => t.Id != to))
            return project.ReplaceClip(clip, _ => [moved]);
        return project.RemoveClip(clip).AddClip(to, moved);
    }

    /// <summary>Moves the start of a clip while the sound stays where it is. It can go back as far as the start of the file.</summary>
    public static Project TrimStart(this Project project, Guid clip, long start) => project.ReplaceClip(clip, c =>
    {
        var by = Math.Clamp(start, Math.Max(0, c.Start - c.Offset), c.End - 1) - c.Start;
        return [FitFades(c with { Start = c.Start + by, Offset = c.Offset + by, Length = c.Length - by })];
    });

    /// <summary>Moves the end of a clip, up to the end of the file.</summary>
    public static Project TrimEnd(this Project project, Guid clip, long end) => project.ReplaceClip(clip, c =>
        [FitFades(c with { Length = Math.Clamp(end - c.Start, 1, c.FileFrames - c.Offset) })]);

    /// <summary>Cuts a clip in two, which sounds the same until one of them is moved. The first part keeps the clip's ID.</summary>
    public static Project SplitClip(this Project project, Guid clip, long at) => project.ReplaceClip(clip, c =>
    {
        if (at <= c.Start || at >= c.End)
            return [c];
        var length = at - c.Start;
        return
        [
            FitFades(c with { Length = length, FadeOut = 0 }),
            FitFades(c with { Id = Guid.NewGuid(), Start = at, Offset = c.Offset + length, Length = c.Length - length, FadeIn = 0 }),
        ];
    });

    /// <summary>Adds a copy of a clip straight after it.</summary>
    public static Project DuplicateClip(this Project project, Guid clip) =>
        project.ReplaceClip(clip, c => [c, c with { Id = Guid.NewGuid(), Start = c.End }]);

    public static Project SetClipGain(this Project project, Guid clip, float decibels) => project.ReplaceClip(clip, c =>
        [c with { GainDb = Math.Clamp(decibels, Project.SilentDb, Project.HighestLevelDb) }]);

    /// <summary>The fades can meet, but not overlap.</summary>
    public static Project SetFades(this Project project, Guid clip, long fadeIn, long fadeOut) => project.ReplaceClip(clip, c =>
        [FitFades(c with { FadeIn = Math.Max(0, fadeIn), FadeOut = Math.Max(0, fadeOut) })]);

    private static Clip FitFades(Clip clip)
    {
        var fadeIn = Math.Min(clip.FadeIn, clip.Length);
        return clip with { FadeIn = fadeIn, FadeOut = Math.Min(clip.FadeOut, clip.Length - fadeIn) };
    }

    private static Project ReplaceClip(this Project project, Guid clip, Func<Clip, ImmutableArray<Clip>> replace)
    {
        foreach (var track in project.Tracks)
        {
            if (track.Clips.FirstOrDefault(c => c.Id == clip) is not { } original)
                continue;
            var replacements = replace(original);
            if (replacements.Length == 1 && replacements[0] == original)
                return project;
            var index = track.Clips.IndexOf(original);
            return project.ChangeTrack(track.Id, t => t with { Clips = t.Clips.RemoveAt(index).InsertRange(index, replacements) });
        }
        return project;
    }
}
