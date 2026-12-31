using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// Remembers the lists that were used recently, however they were changed. Each one is a playlist file in the app's own
/// folder. The files they came from are never touched.
/// </summary>
public sealed class SavedLists
{
    public const int MostLists = 20;

    private readonly string folder;
    private List<SavedList> lists;

    public SavedLists(string folder)
    {
        this.folder = folder;
        lists = Load();
    }

    /// <summary>The latest is first.</summary>
    public IReadOnlyList<SavedList> Lists => lists;

    private string IndexPath => Path.Combine(folder, "lists.json");

    /// <summary>Saves a list, in place of an earlier copy of it, and makes it the latest.</summary>
    /// <returns>What was saved, with its details brought up to date.</returns>
    public SavedList Save(SavedList list, IReadOnlyList<Track> tracks, int current)
    {
        Directory.CreateDirectory(folder);
        PlaylistFile.Write(GetPath(list), tracks);
        var saved = list with { Count = tracks.Count, Current = current, LastUsed = DateTime.UtcNow };
        // Opening the same thing again doesn't need another entry, unless the last one had been changed.
        var dropped = lists.Where(l => l.Id != saved.Id && !l.IsEdited && !saved.IsEdited && IsSamePath(l.Source, saved.Source)).ToList();
        lists = [saved, .. lists.Where(l => l.Id != saved.Id).Except(dropped)];
        dropped.AddRange(lists.Skip(MostLists));
        lists = [.. lists.Take(MostLists)];
        WriteIndex();
        foreach (var old in dropped)
            File.Delete(GetPath(old));
        return saved;
    }

    public List<Track> Read(SavedList list) => PlaylistFile.Read(GetPath(list));

    /// <summary>Finds what has been added to a list's folder since, other than tracks that were taken out of the list.</summary>
    public static List<Track> FindNew(SavedList list, IEnumerable<Track> tracks)
    {
        if (!Directory.Exists(list.Source))
            return [];
        var known = tracks.Select(t => t.Path).Concat(list.Removed).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. FileFinder.Find([list.Source]).Where(t => !known.Contains(t.Path))];
    }

    private static bool IsSamePath(string? a, string? b) => a != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private string GetPath(SavedList list) => Path.Combine(folder, list.Id + ".m3u8");

    private List<SavedList> Load()
    {
        try
        {
            if (!File.Exists(IndexPath))
                return [];
            var found = JsonSerializer.Deserialize<List<SavedList?>>(File.ReadAllText(IndexPath)) ?? [];
            // The name of the file has to be one that this made, as old ones get deleted.
            return [.. found.OfType<SavedList>().Where(l => Guid.TryParseExact(l.Id, "N", out _) && l is { Name: not null, Removed: not null } && File.Exists(GetPath(l)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void WriteIndex()
    {
        var temporary = IndexPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(lists));
        File.Move(temporary, IndexPath, true);
    }
}
