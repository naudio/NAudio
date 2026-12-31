using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NAudioMediaPlayer.Engine;

/// <summary>What a file says about itself. Anything it doesn't say is null.</summary>
public sealed record TrackTags(string? Title, string? Artist, string? Album);

/// <summary>Reads the tags of MP3, FLAC, Ogg Vorbis and Opus files.</summary>
public static class TagReader
{
    /// <summary>Cover art can make tags big, but one bigger than this is damaged.</summary>
    private const int LargestTag = 64 * 1024 * 1024;

    /// <summary>Returns null if there are no tags that it can read.</summary>
    public static TrackTags? Read(string path)
    {
        using var file = File.OpenRead(path);
        return Read(file);
    }

    public static TrackTags? Read(Stream file)
    {
        var id3 = ReadId3v2(file);
        Span<byte> magic = stackalloc byte[4];
        var start = file.Position;
        if (file.ReadAtLeast(magic, 4, false) < 4)
            return id3;
        // FLAC files can have an ID3 tag too, but their own is the one that is meant to be used.
        if (magic.SequenceEqual("fLaC"u8))
            return ReadFlac(file) ?? id3;
        if (magic.SequenceEqual("OggS"u8))
        {
            file.Position = start;
            return ReadOgg(file);
        }
        return id3 ?? ReadId3v1(file);
    }

    private static TrackTags? ReadOgg(Stream file)
    {
        var packets = new OggPackets(file);
        if (packets.Read() == null || packets.Read() is not { } comments)
            return null;
        if (comments.AsSpan().StartsWith("OpusTags"u8))
            return ReadComments(comments.AsSpan(8));
        return comments.AsSpan().StartsWith("\u0003vorbis"u8) ? ReadComments(comments.AsSpan(7)) : null;
    }

    private static TrackTags? ReadFlac(Stream file)
    {
        Span<byte> header = stackalloc byte[4];
        while (file.ReadAtLeast(header, 4, false) == 4)
        {
            var size = header[1] << 16 | header[2] << 8 | header[3];
            if ((header[0] & 0x7F) == 4)
                return ReadExactly(file, size) is { } block ? ReadComments(block) : null;
            if ((header[0] & 0x80) != 0)
                return null;
            file.Position += size;
        }
        return null;
    }

    /// <summary>Reads the "NAME=value" pairs that FLAC, Vorbis and Opus share.</summary>
    private static TrackTags? ReadComments(ReadOnlySpan<byte> data)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!TryTake(ref data, out _) || data.Length < 4)
            return null;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        data = data[4..];
        for (var i = 0u; i < count && TryTake(ref data, out var item); i++)
        {
            var text = Encoding.UTF8.GetString(item);
            var equals = text.IndexOf('=');
            if (equals <= 0)
                continue;
            var name = text[..equals];
            if (!values.TryGetValue(name, out var list))
                values[name] = list = [];
            list.Add(text[(equals + 1)..]);
        }
        return Make(Get("TITLE"), Get("ARTIST"), Get("ALBUM"));

        string? Get(string name) => values.TryGetValue(name, out var list) ? string.Join(", ", list) : null;
    }

    private static bool TryTake(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> item)
    {
        item = default;
        if (data.Length < 4)
            return false;
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (size > data.Length - 4)
            return false;
        item = data.Slice(4, (int)size);
        data = data[(4 + (int)size)..];
        return true;
    }

    /// <summary>Reads the tag at the start of a file, and leaves the file just after it.</summary>
    private static TrackTags? ReadId3v2(Stream file)
    {
        Span<byte> header = stackalloc byte[10];
        if (file.ReadAtLeast(header, 10, false) < 10 || !header.StartsWith("ID3"u8))
        {
            file.Position = 0;
            return null;
        }
        int version = header[3];
        var flags = header[5];
        var size = ReadSevenBitSize(header[6..]);
        var next = 10L + size + ((flags & 0x10) != 0 ? 10 : 0);
        var body = ReadExactly(file, size);
        file.Position = Math.Min(next, file.Length);
        if (body == null || version is < 2 or > 4)
            return null;
        var isEscaped = (flags & 0x80) != 0;
        // Up to version 3, everything is escaped together. After that, each frame is.
        ReadOnlySpan<byte> data = isEscaped && version < 4 ? Unescape(body) : body;
        if ((flags & 0x40) != 0 && version > 2 && data.Length >= 4)
        {
            var extra = version == 4 ? ReadSevenBitSize(data) : BinaryPrimitives.ReadInt32BigEndian(data) + 4L;
            if (extra < 0 || extra > data.Length)
                return null;
            data = data[(int)extra..];
        }
        return ReadId3Frames(data, version);
    }

    private static TrackTags? ReadId3Frames(ReadOnlySpan<byte> data, int version)
    {
        string? title = null, artist = null, album = null;
        var headerSize = version == 2 ? 6 : 10;
        while (data.Length > headerSize && data[0] != 0)
        {
            var id = Encoding.ASCII.GetString(data[..(version == 2 ? 3 : 4)]);
            long size = version switch
            {
                2 => data[3] << 16 | data[4] << 8 | data[5],
                3 => BinaryPrimitives.ReadUInt32BigEndian(data[4..]),
                _ => ReadSevenBitSize(data[4..]),
            };
            if (size > data.Length - headerSize)
                break;
            var frame = data.Slice(headerSize, (int)size);
            var format = version == 4 ? data[9] : 0;
            data = data[(headerSize + (int)size)..];
            // Compressed or encrypted.
            if ((format & 0x0C) != 0)
                continue;
            if ((format & 1) != 0 && frame.Length >= 4)
                frame = frame[4..];
            if ((format & 2) != 0)
                frame = Unescape(frame);
            switch (id)
            {
                case "TIT2" or "TT2":
                    title = ReadId3Text(frame, version);
                    break;
                case "TPE1" or "TP1":
                    artist = ReadId3Text(frame, version);
                    break;
                case "TALB" or "TAL":
                    album = ReadId3Text(frame, version);
                    break;
            }
        }
        return Make(title, artist, album);
    }

    private static string? ReadId3Text(ReadOnlySpan<byte> frame, int version)
    {
        if (frame.Length < 2)
            return null;
        var text = frame[1..];
        var decoded = frame[0] switch
        {
            0 => Encoding.Latin1.GetString(text),
            1 when text.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) => Encoding.BigEndianUnicode.GetString(text),
            1 => Encoding.Unicode.GetString(text),
            2 => Encoding.BigEndianUnicode.GetString(text),
            _ => Encoding.UTF8.GetString(text),
        };
        var values = decoded.Split('\0').Select(v => v.Trim('\uFEFF', ' ')).Where(v => v.Length > 0);
        // Only version 4 can have more than one. Before that, anything after the first is rubbish.
        return string.Join(", ", version == 4 ? values : values.Take(1));
    }

    private static TrackTags? ReadId3v1(Stream file)
    {
        if (file.Length < 128)
            return null;
        file.Position = file.Length - 128;
        if (ReadExactly(file, 128) is not { } tag || !tag.AsSpan().StartsWith("TAG"u8))
            return null;
        return Make(Get(3), Get(33), Get(63));

        string Get(int offset) => Encoding.Latin1.GetString(tag, offset, 30).Split('\0')[0];
    }

    private static TrackTags? Make(string? title, string? artist, string? album)
    {
        var tags = new TrackTags(Clean(title), Clean(artist), Clean(album));
        return tags is { Title: null, Artist: null, Album: null } ? null : tags;

        static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().ReplaceLineEndings(" ");
    }

    /// <summary>These sizes leave out the top bit of each byte, so that they can't look like audio.</summary>
    private static int ReadSevenBitSize(ReadOnlySpan<byte> data) =>
        (data[0] & 0x7F) << 21 | (data[1] & 0x7F) << 14 | (data[2] & 0x7F) << 7 | data[3] & 0x7F;

    /// <summary>Removes the zeros that were put after each 0xFF, for the same reason.</summary>
    private static byte[] Unescape(ReadOnlySpan<byte> data)
    {
        var result = new List<byte>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            result.Add(data[i]);
            if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0)
                i++;
        }
        return [.. result];
    }

    private static byte[]? ReadExactly(Stream file, int size)
    {
        if (size > LargestTag || size > file.Length - file.Position)
            return null;
        var data = new byte[size];
        file.ReadExactly(data);
        return data;
    }
}
