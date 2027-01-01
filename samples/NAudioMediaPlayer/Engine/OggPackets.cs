using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace NAudioMediaPlayer.Engine;

/// <summary>Reads the packets of the first stream in an Ogg file.</summary>
internal sealed class OggPackets(Stream stream)
{
    private const int HeaderSize = 27;
    private const byte ContinuedFlag = 1;

    /// <summary>Where a page is in the file.</summary>
    /// <param name="Offset">The first byte of the page.</param>
    /// <param name="Granule">The time at the end of the last packet to finish on the page, or -1 if none do.</param>
    /// <param name="IsContinued">Whether it starts with the rest of a packet from the page before.</param>
    public readonly record struct Page(long Offset, long Granule, bool IsContinued);

    private readonly byte[] header = new byte[HeaderSize];
    private readonly byte[] sizes = new byte[255];
    private readonly ArrayBufferWriter<byte> packet = new();
    private int? serial;
    private int sizeCount;
    private int nextSize;

    /// <summary>The next packet, or null at the end of the file.</summary>
    public byte[]? Read()
    {
        packet.ResetWrittenCount();
        while (true)
        {
            while (nextSize < sizeCount)
            {
                var size = sizes[nextSize++];
                // It returns more than it was asked for.
                if (size > 0 && stream.ReadAtLeast(packet.GetSpan(size)[..size], size, false) < size)
                    return null;
                packet.Advance(size);
                if (size < 255)
                    return packet.WrittenSpan.ToArray();
            }
            if (ReadPage() is not { } page)
                return null;
            if (page.IsContinued && packet.WrittenCount == 0)
                SkipRestOfPacket();
            else if (!page.IsContinued)
                packet.ResetWrittenCount();
        }
    }

    /// <summary>Lists the pages from here to the end, without reading what is in them.</summary>
    public List<Page> ReadIndex()
    {
        var pages = new List<Page>();
        while (ReadPage() is { } page)
        {
            pages.Add(page);
            stream.Position += GetBodySize();
        }
        return pages;
    }

    /// <summary>Goes to a page, so that <see cref="Read"/> returns the first packet that starts there.</summary>
    public void Seek(long offset)
    {
        stream.Position = offset;
        nextSize = sizeCount = 0;
    }

    /// <summary>Reads the start of the next page of this stream. Other streams, such as video, are skipped.</summary>
    private Page? ReadPage()
    {
        while (true)
        {
            nextSize = sizeCount = 0;
            var offset = stream.Position;
            // A file that stops part way through a page can still be played up to there.
            if (stream.ReadAtLeast(header, HeaderSize, false) < HeaderSize || !header.AsSpan(0, 4).SequenceEqual("OggS"u8))
                return null;
            int count = header[26];
            if (stream.ReadAtLeast(sizes.AsSpan(0, count), count, false) < count)
                return null;
            sizeCount = count;
            var pageSerial = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(14));
            serial ??= pageSerial;
            if (serial == pageSerial)
                return new Page(offset, BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(6)), (header[5] & ContinuedFlag) != 0);
            stream.Position += GetBodySize();
        }
    }

    private void SkipRestOfPacket()
    {
        while (nextSize < sizeCount)
        {
            var size = sizes[nextSize++];
            stream.Position += size;
            if (size < 255)
                return;
        }
    }

    private int GetBodySize()
    {
        var total = 0;
        foreach (var size in sizes.AsSpan(0, sizeCount))
            total += size;
        return total;
    }
}
