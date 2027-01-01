using System;
using System.IO;
using System.Linq;

namespace NAudioMediaPlayer.Engine;

/// <summary>Finds the picture for a track.</summary>
public static class CoverArt
{
    private static readonly string[] Names = ["cover", "folder", "front", "album"];
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];

    /// <summary>
    /// Returns the picture in the file, or one with a likely name in the same folder, as the bytes of an image file.
    /// </summary>
    /// <param name="path">The track.</param>
    /// <param name="canDownload">Whether to read files that are only online, which downloads them.</param>
    public static byte[]? Find(string path, bool canDownload = false)
    {
        if (Track.IsUrl(path))
            return null;
        try
        {
            if (CanRead(path) && TagReader.Read(path, true)?.Picture is { } picture)
                return picture;
            var beside = Names.SelectMany(n => Extensions.Select(e => Path.Combine(Path.GetDirectoryName(path)!, n + e)))
                .FirstOrDefault(f => File.Exists(f) && CanRead(f));
            return beside == null ? null : File.ReadAllBytes(beside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        bool CanRead(string file) => canDownload || !FileFinder.IsOnlineOnly(file);
    }
}
