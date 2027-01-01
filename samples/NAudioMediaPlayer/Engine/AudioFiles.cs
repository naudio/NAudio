using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.Vorbis;
using NAudio.Wave;

namespace NAudioMediaPlayer.Engine;

/// <summary>Chooses how to read each kind of file.</summary>
public static class AudioFiles
{
    /// <summary>The files to look for in folders.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
        [".mp3", ".flac", ".m4a", ".aac", ".wma", ".ogg", ".oga", ".opus", ".wav", ".aif", ".aiff"];

    public static TrackReader Open(string path)
    {
        if (Track.IsUrl(path))
            throw new NotSupportedException("Internet streams can't be played yet.");
        if (!File.Exists(path))
            throw new FileNotFoundException("The file isn't there any more.");
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".opus":
                return new TrackReader(new OpusFileReader(path));
            case ".ogg" or ".oga":
                return new TrackReader(IsOpus(path) ? new OpusFileReader(path) : new VorbisWaveReader(path));
            case ".mp3" when OperatingSystem.IsWindows():
                return OpenMp3(path);
            default:
                return new TrackReader(new AudioFileReader(path));
        }
    }

    /// <summary>Says what went wrong in a way that makes sense to somebody who only wanted to hear some music.</summary>
    public static string Explain(Exception exception) => exception is ExternalException or InvalidCastException
        ? "Windows can't play this file. It could be damaged, or need a codec that isn't installed."
        : exception.Message;

    /// <summary>
    /// <see cref="Mp3FileReader"/> always starts at the same place, so the encoder's silence can be removed exactly.
    /// Media Foundation, which <see cref="AudioFileReader"/> uses, drops a different amount from different files.
    /// </summary>
    private static TrackReader OpenMp3(string path)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        Mp3FileReader reader;
        try
        {
            // Otherwise it returns silence after two quick seeks. Decoding ahead, that could be minutes of it.
            reader = new Mp3FileReader(path) { SilenceWhileScrubbing = false };
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException) || ex is InvalidDataException)
        {
            // Media Foundation is more forgiving of odd files.
            return new TrackReader(new AudioFileReader(path));
        }
        return new TrackReader(reader, GaplessInfo.Read(reader.XingHeader));
    }

    private static bool IsOpus(string path)
    {
        using var file = File.OpenRead(path);
        return new OggPackets(file).Read() is { } head && head.AsSpan().StartsWith("OpusHead"u8);
    }
}
