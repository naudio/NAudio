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

/// <summary>How far apart to repeat a clip.</summary>
public enum RepeatStep
{
    Beat,
    TwoBeats,
    Bar,
    TwoBars,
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

    /// <summary>Adds a copy of a clip somewhere else, which uses the same file. There is nothing to do if it would be on top of the original.</summary>
    /// <param name="project">The project.</param>
    /// <param name="clip">The clip to copy.</param>
    /// <param name="copy">The ID for the copy.</param>
    /// <param name="start">Where the copy starts.</param>
    /// <param name="toTrack">The track to put it on, or null for the same one.</param>
    public static Project CopyClip(this Project project, Guid clip, Guid copy, long start, Guid? toTrack = null)
    {
        if (project.FindClip(clip) is not { } original)
            return project;
        start = Math.Max(0, start);
        var from = project.Tracks.First(t => t.Clips.Contains(original)).Id;
        var to = project.Tracks.Any(t => t.Id == toTrack) ? toTrack!.Value : from;
        return to == from && start == original.Start ? project : project.AddClip(to, original with { Id = copy, Start = start });
    }

    /// <summary>Adds copies of a clip after it at regular steps. It leaves out any that are there already.</summary>
    /// <param name="project">The project.</param>
    /// <param name="clip">The clip to repeat.</param>
    /// <param name="step">How far apart they start.</param>
    /// <param name="from">The first place that one can start.</param>
    /// <param name="to">They all start before this.</param>
    public static Project RepeatClip(this Project project, Guid clip, RepeatStep step, long from, long to)
    {
        // Places on the grid are rounded, so two that should be the same can be a frame or two apart.
        const int Tolerance = 2;
        if (project.FindClip(clip) is not { } original)
            return project;
        var time = new TimeGrid(project);
        var frames = step switch
        {
            RepeatStep.TwoBeats => time.FramesPerBeat * 2,
            RepeatStep.Bar => time.FramesPerBar,
            RepeatStep.TwoBars => time.FramesPerBar * 2,
            _ => time.FramesPerBeat,
        };
        var track = project.Tracks.First(t => t.Clips.Contains(original));
        var same = track.Clips.Where(c => c.File == original.File && c.Offset == original.Offset).Select(c => c.Start).ToArray();
        var copies = new List<Clip>();
        for (var i = 1; ; i++)
        {
            // From the original each time, so that rounding doesn't build up.
            var start = original.Start + (long)Math.Round(i * frames);
            if (start >= to - Tolerance)
                break;
            if (start >= from - Tolerance && !same.Any(s => Math.Abs(s - start) <= Tolerance))
                copies.Add(original with { Id = Guid.NewGuid(), Start = start });
        }
        return copies.Count == 0 ? project : project.ChangeTrack(track.Id, t => t with { Clips = t.Clips.AddRange(copies) });
    }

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
    /// <param name="copy">The ID for a copy, to leave the original where it is and drag that instead.</param>
    public static Project DragClip(this Project project, Guid clip, ClipPart part, long by, GridSize grid, Guid? toTrack = null, Guid? copy = null)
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
            _ when copy is { } id => project.CopyClip(clip, id, time.Snap(original.Start + by, grid), toTrack),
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
