using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace NAudioDaw.Engine;

/// <summary>The parts of a clip that can be dragged.</summary>
public enum ClipPart
{
    Body,
    Start,
    End,
    FadeIn,
    FadeOut,
}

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

    /// <summary>Adds an effect after any others on the track.</summary>
    public static Project AddEffect(this Project project, Guid track, EffectSlot effect) =>
        project.ChangeTrack(track, t => t with { Effects = t.Effects.Add(effect) });

    public static Project RemoveEffect(this Project project, Guid effect) =>
        project.EditEffects(effect, (effects, index) => effects.RemoveAt(index));

    /// <summary>Moves an effect earlier or later on its track.</summary>
    public static Project MoveEffect(this Project project, Guid effect, int by) => project.EditEffects(effect, (effects, index) =>
    {
        var to = Math.Clamp(index + by, 0, effects.Length - 1);
        return to == index ? effects : effects.RemoveAt(index).Insert(to, effects[index]);
    });

    /// <summary>Changes an effect on a track, or the reverb, delay or limiter.</summary>
    public static Project ChangeEffect(this Project project, Guid effect, Func<EffectSlot, EffectSlot> change)
    {
        if (project.Reverb.Id == effect)
            return project with { Reverb = change(project.Reverb) };
        if (project.Delay.Id == effect)
            return project with { Delay = change(project.Delay) };
        if (project.Limiter.Id == effect)
            return project with { Limiter = change(project.Limiter) };
        return project.EditEffects(effect, (effects, index) => effects.SetItem(index, change(effects[index])));
    }

    public static EffectSlot? FindEffect(this Project project, Guid effect) =>
        project.Tracks.SelectMany(t => t.Effects).Append(project.Reverb).Append(project.Delay).Append(project.Limiter).FirstOrDefault(e => e.Id == effect);

    public static Project AddClip(this Project project, Guid track, Clip clip) =>
        project.ChangeTrack(track, t => t with { Clips = t.Clips.Add(clip) });

    /// <summary>Adds what has been recorded. If a track has been removed since then, it gets a new one.</summary>
    public static Project AddTakes(this Project project, IEnumerable<(Take Take, Clip Clip)> takes)
    {
        foreach (var (take, clip) in takes)
        {
            project = project.Tracks.Any(t => t.Id == take.Track)
                ? project.AddClip(take.Track, clip)
                : project.AddTrack(new Track(take.TrackName) { Clips = [clip] });
        }
        return project;
    }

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

    /// <summary>Gives a clip a name of its own. An empty one goes back to the name of the file, which never changes.</summary>
    public static Project RenameClip(this Project project, Guid clip, string name) => project.ReplaceClip(clip, c =>
    {
        name = name.Trim();
        return [name == c.DisplayName ? c : c with { Name = name.Length > 0 ? name : null }];
    });

    public static Project SetClipGain(this Project project, Guid clip, float decibels) => project.ReplaceClip(clip, c =>
        [c with { GainDb = Math.Clamp(decibels, Project.SilentDb, Project.HighestLevelDb) }]);

    /// <summary>The fades can meet, but not overlap.</summary>
    public static Project SetFades(this Project project, Guid clip, long fadeIn, long fadeOut) => project.ReplaceClip(clip, c =>
        [FitFades(c with { FadeIn = Math.Max(0, fadeIn), FadeOut = Math.Max(0, fadeOut) })]);

    /// <summary>Drags part of a clip. Its edges snap to the grid, but fades don't, as they are usually much shorter.</summary>
    /// <param name="project">The project before the drag began.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="part">What is being dragged.</param>
    /// <param name="by">How far it has gone from where it began.</param>
    /// <param name="grid">What to snap to.</param>
    /// <param name="toTrack">The track to move it to, if the whole clip is being dragged.</param>
    public static Project DragClip(this Project project, Guid clip, ClipPart part, long by, GridSize grid, Guid? toTrack = null)
    {
        if (project.FindClip(clip) is not { } original)
            return project;
        var time = new TimeGrid(project);
        return part switch
        {
            ClipPart.Start => project.TrimStart(clip, time.Snap(original.Start + by, grid)),
            ClipPart.End => project.TrimEnd(clip, time.Snap(original.End + by, grid)),
            ClipPart.FadeIn => project.SetFades(clip, Math.Min(original.FadeIn + by, original.Length - original.FadeOut), original.FadeOut),
            ClipPart.FadeOut => project.SetFades(clip, original.FadeIn, original.FadeOut - by),
            _ => project.MoveClip(clip, time.Snap(original.Start + by, grid), toTrack),
        };
    }

    private static Project EditEffects(this Project project, Guid effect, Func<ImmutableArray<EffectSlot>, int, ImmutableArray<EffectSlot>> edit)
    {
        foreach (var track in project.Tracks)
        {
            for (var i = 0; i < track.Effects.Length; i++)
            {
                if (track.Effects[i].Id == effect)
                    return project.ChangeTrack(track.Id, t => t with { Effects = edit(t.Effects, i) });
            }
        }
        return project;
    }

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
