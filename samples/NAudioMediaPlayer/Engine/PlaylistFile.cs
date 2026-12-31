using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace NAudioMediaPlayer.Engine;

/// <summary>Reads and writes M3U playlists: text files with a path or URL on each line.</summary>
public static class PlaylistFile
{
    private const string Info = "#EXTINF:";

    public static IReadOnlyList<string> Extensions { get; } = [".m3u8", ".m3u"];

    public static bool IsPlaylist(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static List<Track> Read(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var tracks = new List<Track>();
        string? title = null;
        TimeSpan? duration = null;
        foreach (var line in Decode(File.ReadAllBytes(path)).Split('\n', '\r').Select(l => l.Trim()))
        {
            if (line.StartsWith(Info, StringComparison.OrdinalIgnoreCase))
            {
                (duration, title) = ParseInfo(line[Info.Length..]);
            }
            else if (line.Length > 0 && line[0] != '#')
            {
                if (Resolve(line, folder) is { } file)
                    tracks.Add(new Track(file) { Title = title, Duration = duration });
                title = null;
                duration = null;
            }
        }
        return tracks;
    }

    /// <summary>Saves a playlist, which can be moved along with any tracks that are in or below its folder.</summary>
    public static void Write(string path, IEnumerable<Track> tracks)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var text = new StringBuilder("#EXTM3U\r\n");
        foreach (var track in tracks)
        {
            var seconds = track.Duration is { } duration ? (long)Math.Round(duration.TotalSeconds) : -1;
            var name = track.DisplayName.ReplaceLineEndings(" ");
            text.Append(CultureInfo.InvariantCulture, $"{Info}{seconds},{name}\r\n{Shorten(track.Path, folder)}\r\n");
        }
        // Write it all before replacing what is there, so that a full disk can't lose a playlist.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, text.ToString());
        File.Move(temporary, path, true);
    }

    /// <summary>Most playlists are UTF-8 now, but old ones use the code page of the computer they came from.</summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static (TimeSpan? Duration, string? Title) ParseInfo(string text)
    {
        var comma = text.IndexOf(',');
        if (comma < 0)
            return (null, null);
        // Some have extra attributes after the number.
        var number = text[..comma].Split(' ')[0];
        var isKnown = double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and < 1e7;
        var title = text[(comma + 1)..].Trim();
        return (isKnown ? TimeSpan.FromSeconds(seconds) : null, title.Length > 0 ? title : null);
    }

    private static string? Resolve(string line, string folder)
    {
        if (Track.IsUrl(line))
            return line;
        try
        {
            if (Uri.TryCreate(line, UriKind.Absolute, out var uri) && uri.IsFile)
                line = uri.LocalPath;
            return Path.GetFullPath(line, folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string Shorten(string path, string folder)
    {
        if (Track.IsUrl(path))
            return path;
        var relative = Path.GetRelativePath(folder, path);
        // One that starts with # would look like a comment.
        return relative.StartsWith("..", StringComparison.Ordinal) || relative[0] == '#' ? path : relative;
    }
}
