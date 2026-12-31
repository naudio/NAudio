using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NAudioMediaPlayer.Engine;

/// <summary>Turns whatever was dropped on the player into tracks.</summary>
public static class FileFinder
{
    /// <summary>Set by OneDrive and others on files that are downloaded when read. .NET has no name for it.</summary>
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>
    /// Finds the audio files in some folders, and the folders inside them, and the tracks in some playlists.
    /// Playlists found inside folders are ignored, as their tracks are usually there too.
    /// </summary>
    /// <param name="paths">Files, folders and playlists. Files are added whatever their extension.</param>
    public static List<Track> Find(IEnumerable<string> paths)
    {
        var tracks = new List<Track>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                tracks.AddRange(FindInFolder(path).Select(f => new Track(f)));
            else if (PlaylistFile.IsPlaylist(path))
                tracks.AddRange(PlaylistFile.Read(path));
            else
                tracks.Add(new Track(Path.GetFullPath(path)));
        }
        return tracks;
    }

    /// <summary>True if reading a file would download it.</summary>
    public static bool IsOnlineOnly(string path) => (File.GetAttributes(path) & (FileAttributes.Offline | RecallOnDataAccess)) != 0;

    private static IEnumerable<string> FindInFolder(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return Directory.EnumerateFiles(Path.GetFullPath(folder), "*", options)
            .Where(f => AudioFiles.Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Order(NaturalComparer.Instance);
    }
}
