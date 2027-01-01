using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NAudioMediaPlayer.Engine;

/// <summary>Reads the tags of M4A files, in the way that iTunes writes them.</summary>
internal static class Mp4TagReader
{
    /// <summary>A file is made of boxes, which can have other boxes in them.</summary>
    /// <param name="Type">Four characters.</param>
    /// <param name="Start">Where its contents start.</param>
    /// <param name="End">Where they end.</param>
    private readonly record struct Box(string Type, long Start, long End);

    /// <summary>Whether the start of a file looks like one of these.</summary>
    public static bool IsMp4(ReadOnlySpan<byte> start) => start.Length >= 8 && start[4..].StartsWith("ftyp"u8);

    public static TrackTags? Read(Stream file, bool withPicture)
    {
        if (Find(file, new Box("", 0, file.Length), "moov") is not { } movie
            || Find(file, movie, "udta") is not { } userData
            || Find(file, userData, "meta") is not { } meta)
        {
            return null;
        }
        // This one has four more bytes before its contents, but not in every file.
        if ((Find(file, meta with { Start = meta.Start + 4 }, "ilst") ?? Find(file, meta, "ilst")) is not { } list)
            return null;
        string? title = null, artist = null, album = null, albumArtist = null;
        int? number = null, disc = null;
        byte[]? picture = null;
        foreach (var item in GetBoxes(file, list))
        {
            switch (item.Type)
            {
                case "\u00A9nam":
                    title = ReadText(file, item);
                    break;
                case "\u00A9ART":
                    artist = ReadText(file, item);
                    break;
                case "\u00A9alb":
                    album = ReadText(file, item);
                    break;
                case "aART":
                    albumArtist = ReadText(file, item);
                    break;
                case "trkn":
                    number = ReadNumber(file, item);
                    break;
                case "disk":
                    disc = ReadNumber(file, item);
                    break;
                case "covr" when withPicture:
                    picture ??= ReadValues(file, item) is [{ Length: > 0 } first, ..] ? first : null;
                    break;
            }
        }
        return TagReader.Make(title, artist, album, albumArtist, number, disc, picture);
    }

    private static string? ReadText(Stream file, Box item) => string.Join(", ", ReadValues(file, item).ConvertAll(Encoding.UTF8.GetString));

    /// <summary>Two bytes that aren't used, then the number, and then how many there are.</summary>
    private static int? ReadNumber(Stream file, Box item) =>
        ReadValues(file, item) is [{ Length: >= 4 } value, ..] ? BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(2)) : null;

    private static List<byte[]> ReadValues(Stream file, Box item)
    {
        var values = new List<byte[]>();
        foreach (var box in GetBoxes(file, item))
        {
            // The type and language of the value come first.
            if (box.Type != "data" || box.End - box.Start < 8 || box.End - box.Start > TagReader.LargestTag)
                continue;
            file.Position = box.Start + 8;
            if (TagReader.ReadExactly(file, (int)(box.End - box.Start - 8)) is { } value)
                values.Add(value);
        }
        return values;
    }

    private static Box? Find(Stream file, Box parent, string type)
    {
        foreach (var box in GetBoxes(file, parent))
        {
            if (box.Type == type)
                return box;
        }
        return null;
    }

    private static IEnumerable<Box> GetBoxes(Stream file, Box parent)
    {
        var header = new byte[16];
        var offset = parent.Start;
        while (offset + 8 <= parent.End)
        {
            file.Position = offset;
            if (file.ReadAtLeast(header.AsSpan(0, 8), 8, false) < 8)
                yield break;
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerSize = 8;
            if (size == 1)
            {
                // Too big for 32 bits, so there is a 64-bit one as well.
                if (file.ReadAtLeast(header.AsSpan(8, 8), 8, false) < 8)
                    yield break;
                size = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(8));
                headerSize = 16;
            }
            else if (size == 0)
            {
                size = parent.End - offset;
            }
            if (size < headerSize || size > parent.End - offset)
                yield break;
            yield return new Box(Encoding.Latin1.GetString(header, 4, 4), offset + headerSize, offset + size);
            offset += size;
        }
    }
}
