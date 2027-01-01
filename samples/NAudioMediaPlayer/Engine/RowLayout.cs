using System;
using System.Collections.Generic;
using System.Linq;

namespace NAudioMediaPlayer.Engine;

/// <summary>What to show for each track in the playlist.</summary>
public enum RowStyle
{
    /// <summary>Whatever suits the tracks.</summary>
    Automatic,

    ArtistAndTitle,
    ArtistTitleAndAlbum,
    TrackNumberAndTitle,
    FileName,
}

/// <summary>How to show tracks in the playlist, once it is known what is in it.</summary>
/// <param name="Style">Anything but automatic.</param>
/// <param name="ShowsArtist">Whether to put the artist after the track number.</param>
/// <param name="ShowsDisc">Whether to put the disc before the track number.</param>
/// <param name="Digits">The length of the longest track number.</param>
public sealed record RowLayout(RowStyle Style, bool ShowsArtist = false, bool ShowsDisc = false, int Digits = 1)
{
    public static RowLayout Default { get; } = new(RowStyle.ArtistAndTitle);

    /// <summary>
    /// Chooses how to show some tracks. An album has track numbers, as the rest would be the same on every row, and a mixture
    /// has album names. Tracks with no tags, or that are only online, don't count.
    /// </summary>
    /// <param name="wanted">What was asked for.</param>
    /// <param name="tracks">Everything in the list.</param>
    /// <param name="isComplete">False if some of the files haven't been read yet.</param>
    /// <returns>Null if it is too soon to tell.</returns>
    public static RowLayout? Choose(RowStyle wanted, IEnumerable<Track> tracks, bool isComplete)
    {
        if (wanted is RowStyle.ArtistAndTitle or RowStyle.ArtistTitleAndAlbum or RowStyle.FileName)
            return new RowLayout(wanted);
        var known = tracks.Where(t => t.HasTags).ToArray();
        if (wanted == RowStyle.TrackNumberAndTitle)
            return MakeNumbered(known, false);
        var mixture = new RowLayout(RowStyle.ArtistTitleAndAlbum);
        if (known.Any(t => t.Album == null || !IsSame(t.Album, known[0].Album) || !IsSame(t.AlbumArtist, known[0].AlbumArtist)))
            return mixture;
        // The next one could be from another album.
        if (!isComplete)
            return null;
        if (known.Length < 2)
            return mixture;
        var hasOneArtist = known.All(t => IsSame(t.Artist, known[0].Artist));
        // Two artists can both have a "Greatest Hits", and then both have a first track.
        if (!hasOneArtist && known.Where(t => t.Number != null).GroupBy(t => (t.Disc, t.Number)).Any(g => g.Any(t => !IsSame(t.Artist, g.First().Artist))))
            return mixture;
        return MakeNumbered(known, !hasOneArtist);
    }

    /// <summary>What to show for a track.</summary>
    public string GetText(Track track)
    {
        if (Style == RowStyle.FileName)
            return track.FileName;
        if (Style != RowStyle.TrackNumberAndTitle || !track.HasTags || track.Title == null)
            return track.DisplayName;
        var name = ShowsArtist ? track.DisplayName : track.Title;
        if (track.Number is not { } number)
            return name;
        // A figure space is as wide as a digit, so that the titles line up.
        return ShowsDisc && track.Disc is { } disc ? $"{disc}-{number:00}. {name}" : $"{number.ToString().PadLeft(Digits, '\u2007')}. {name}";
    }

    /// <summary>What to show after that, less clearly, or null.</summary>
    public string? GetDetail(Track track) => Style == RowStyle.ArtistTitleAndAlbum ? track.Album : null;

    private static RowLayout MakeNumbered(Track[] tracks, bool showsArtist) => new(
        RowStyle.TrackNumberAndTitle,
        showsArtist,
        tracks.Where(t => t.Disc != null).Select(t => t.Disc).Distinct().Count() > 1,
        tracks.Max(t => t.Number) >= 10 ? 2 : 1);

    private static bool IsSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
