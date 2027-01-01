using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace NAudioMediaPlayer.Engine;

/// <summary>Reads the tags of WMA files.</summary>
internal static class WmaTagReader
{
    private const int HeaderSize = 30;
    private static readonly Guid Header = new("75B22630-668E-11CF-A6D9-00AA0062CE6C");
    private static readonly Guid Description = new("75B22633-668E-11CF-A6D9-00AA0062CE6C");
    private static readonly Guid MoreDescription = new("D2D0A440-E307-11D2-97F0-00A0C95EA850");

    /// <summary>Whether the start of a file looks like one of these.</summary>
    public static bool IsWma(ReadOnlySpan<byte> start) => start.StartsWith(Header.ToByteArray().AsSpan(0, 8));

    public static TrackTags? Read(Stream file, bool withPicture)
    {
        file.Position = 0;
        if (TagReader.ReadExactly(file, HeaderSize) is not { } start || new Guid(start.AsSpan(0, 16)) != Header)
            return null;
        var size = BinaryPrimitives.ReadUInt64LittleEndian(start.AsSpan(16));
        if (size is < HeaderSize or > TagReader.LargestTag || TagReader.ReadExactly(file, (int)size - HeaderSize) is not { } body)
            return null;
        var tags = new Found();
        // It is a list of parts, each with an ID and a size.
        ReadOnlySpan<byte> data = body;
        while (data.Length >= 24)
        {
            var partSize = BinaryPrimitives.ReadUInt64LittleEndian(data[16..]);
            if (partSize < 24 || partSize > (ulong)data.Length)
                break;
            var id = new Guid(data[..16]);
            var part = data[24..(int)partSize];
            if (id == Description)
                ReadDescription(part, tags);
            else if (id == MoreDescription)
                ReadMore(part, tags, withPicture);
            data = data[(int)partSize..];
        }
        return TagReader.Make(tags.Title, tags.Artist, tags.Album, tags.AlbumArtist, tags.Number, tags.Disc, tags.Picture);
    }

    /// <summary>Five lengths, and then the text of each. The first two are the title and artist.</summary>
    private static void ReadDescription(ReadOnlySpan<byte> data, Found tags)
    {
        if (data.Length < 10)
            return;
        int title = BinaryPrimitives.ReadUInt16LittleEndian(data), artist = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        data = data[10..];
        if (title + artist > data.Length)
            return;
        tags.Title = GetText(data[..title]);
        tags.Artist = GetText(data.Slice(title, artist));
    }

    /// <summary>Any number of names and values.</summary>
    private static void ReadMore(ReadOnlySpan<byte> data, Found tags, bool withPicture)
    {
        if (data.Length < 2)
            return;
        data = data[2..];
        while (TryTake(ref data, out var name) && data.Length >= 2)
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(data);
            data = data[2..];
            if (!TryTake(ref data, out var value))
                return;
            switch (GetText(name))
            {
                case "WM/AlbumTitle":
                    tags.Album = GetText(value);
                    break;
                case "WM/AlbumArtist":
                    tags.AlbumArtist = GetText(value);
                    break;
                case "WM/TrackNumber":
                    tags.Number = GetNumber(type, value);
                    break;
                case "WM/PartOfSet":
                    tags.Disc = GetNumber(type, value);
                    break;
                case "WM/Picture" when withPicture:
                    tags.Picture ??= GetPicture(value);
                    break;
            }
        }
    }

    /// <summary>Its kind and size, the type of image and a description, which both end with a zero, and then the image.</summary>
    private static byte[]? GetPicture(ReadOnlySpan<byte> data)
    {
        if (data.Length < 5)
            return null;
        data = data[5..];
        for (var i = 0; i < 2; i++)
        {
            var end = 0;
            while (end + 1 < data.Length && (data[end] != 0 || data[end + 1] != 0))
                end += 2;
            if (end + 2 > data.Length)
                return null;
            data = data[(end + 2)..];
        }
        return data.IsEmpty ? null : data.ToArray();
    }

    private static int? GetNumber(int type, ReadOnlySpan<byte> value)
    {
        const int text = 0;
        if (type == text)
            return TagReader.ParseNumber(GetText(value));
        return value.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(value) : null;
    }

    private static string GetText(ReadOnlySpan<byte> data) => Encoding.Unicode.GetString(data).TrimEnd('\0');

    private static bool TryTake(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> item)
    {
        item = default;
        if (data.Length < 2)
            return false;
        int size = BinaryPrimitives.ReadUInt16LittleEndian(data);
        if (size > data.Length - 2)
            return false;
        item = data.Slice(2, size);
        data = data[(2 + size)..];
        return true;
    }

    private sealed class Found
    {
        public string? Title { get; set; }

        public string? Artist { get; set; }

        public string? Album { get; set; }

        public string? AlbumArtist { get; set; }

        public int? Number { get; set; }

        public int? Disc { get; set; }

        public byte[]? Picture { get; set; }
    }
}
