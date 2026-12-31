using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace NAudioMediaPlayer.Engine;

/// <summary>Finds tracks from a few letters.</summary>
public static class TrackSearch
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>Finds the tracks that have every word somewhere in their name, album or file name. Accents don't matter.</summary>
    public static IEnumerable<Track> Find(IEnumerable<Track> tracks, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return tracks.Where(t => words.All(w => Contains(t.DisplayName, w) || Contains(t.Album, w) || Contains(Path.GetFileName(t.Path), w)));
    }

    private static bool Contains(string? text, string word) =>
        text != null && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, Loose) >= 0;
}
