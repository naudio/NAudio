using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using NAudio.Utils;

namespace NAudio.Wave;

/// <summary>
/// Reader of RIFF chunks from a WAV file
/// </summary>
internal class WaveFileChunkReader
{
    private WaveFormat waveFormat;
    private long dataChunkPosition;
    private long dataChunkLength;
    private List<RiffChunk> riffChunks;
    private readonly bool strictMode;
    private bool isRf64;
    private readonly bool storeAllChunks;
    private long riffSize;

    /// <summary>
    /// Creates a new WaveFileChunkReader
    /// </summary>
    public static WaveFileChunkReader Create(Stream stream)
    {
        return new WaveFileChunkReader(stream);
    }

    private WaveFileChunkReader(Stream stream)
    {
        storeAllChunks = true;
        strictMode = false;
        ReadWaveHeader(stream);
    }

    /// <summary>
    /// Read the WAV header
    /// </summary>
    [MemberNotNull(nameof(waveFormat), nameof(riffChunks))]
    public void ReadWaveHeader(Stream stream)
    {
        this.dataChunkPosition = -1;
        this.waveFormat = null!;
        this.riffChunks = new List<RiffChunk>();
        this.dataChunkLength = 0;
        ReadRiffHeader(stream);
        this.riffSize = stream.ReadUIntLittleEndian(); // read the file size (minus 8 bytes)

        if (stream.ReadIntLittleEndian() != ChunkIdentifier.ChunkIdentifierToInt32("WAVE"u8))
        {
            throw new FormatException("Not a WAVE file - no WAVE header");
        }

        if (isRf64)
        {
            ReadDs64Chunk(stream);
        }

        int dataChunkId = ChunkIdentifier.ChunkIdentifierToInt32("data"u8);
        int formatChunkId = ChunkIdentifier.ChunkIdentifierToInt32("fmt "u8);

        // sometimes a file has more data than is specified after the RIFF header
        long stopPosition = Math.Min(riffSize + 8, stream.Length);

        // this -8 is so we can be sure that there are at least 8 bytes for a chunk id and length
        while (stream.Position <= stopPosition - 8)
        {
            long chunkStartPosition = stream.Position;
            Int32 chunkIdentifier = stream.ReadIntLittleEndian();
            var chunkLength = stream.ReadUIntLittleEndian();
            if (chunkIdentifier == dataChunkId)
            {
                dataChunkPosition = stream.Position;
                if (!isRf64) // we already know the dataChunkLength if this is an RF64 file
                {
                    // Some encoders (e.g. FFmpeg writing WAV to a non-seekable pipe) leave a
                    // placeholder data chunk size such as 0xFFFF1000 that is larger than the
                    // bytes actually present. Clamp to what the stream really contains so a
                    // MemoryStream (which cannot seek past its end) doesn't throw, and so the
                    // reported length reflects the available samples. See issue #1090.
                    long availableBytes = stream.Length - dataChunkPosition;
                    dataChunkLength = chunkLength > availableBytes ? availableBytes : chunkLength;
                }
                stream.Position += dataChunkLength;
            }
            else if (chunkIdentifier == formatChunkId)
            {
                if (chunkLength > Int32.MaxValue)
                    throw new InvalidDataException($"Format chunk length must be between 0 and {Int32.MaxValue}.");
                waveFormat = WaveFormat.FromFormatChunk(new BinaryReader(stream), (int)chunkLength);
                // The format parser stops at the fields it understands, and clamps a
                // nonsensical chunk length rather than allocating for it. Resume at the end of
                // the chunk the file declared so an odd fmt chunk can't desynchronise the walk.
                long formatChunkEnd = chunkStartPosition + 8 + chunkLength;
                if (formatChunkEnd <= stream.Length)
                {
                    stream.Position = formatChunkEnd;
                }
            }
            else
            {
                // check for invalid chunk length
                if (chunkLength > stream.Length - stream.Position)
                {
                    if (strictMode)
                    {
                        Debug.Assert(false, $"Invalid chunk length {chunkLength}, pos: {stream.Position}. length: {stream.Length}");
                    }
                    // an exception will be thrown further down if we haven't got a format and data chunk yet,
                    // otherwise we will tolerate this file despite it having corrupt data at the end
                    break;
                }
                if (storeAllChunks)
                {
                    if (chunkLength > Int32.MaxValue)
                        throw new InvalidDataException($"RiffChunk chunk length must be between 0 and {Int32.MaxValue}.");
                    riffChunks.Add(GetRiffChunk(stream, chunkIdentifier, (int)chunkLength));
                }
                stream.Position += chunkLength;
            }

            // All Chunks have to be word aligned.
            // https://www.tactilemedia.com/info/MCI_Control_Info.html
            // "If the chunk size is an odd number of bytes, a pad byte with value zero is
            //  written after ckData. Word aligning improves access speed (for chunks resident in memory)
            //  and maintains compatibility with EA IFF. The ckSize value does not include the pad byte."
            if (((chunkLength % 2) != 0) && stream.Position < stream.Length)
            {
                // Read the pad byte directly. BinaryReader.PeekChar() decodes bytes as
                // UTF-8 and throws on non-text data (see issue #959); ReadByte() does not.
                if (stream.ReadByte() != 0)
                {
                    // Not a pad byte: this file isn't word-aligned. Put the byte back so
                    // it's read as the start of the next chunk.
                    stream.Position--;
                }
            }

            // Every iteration reads an 8-byte header, so the position must have moved on.
            // If a size field sent us backwards, continuing would loop forever. See #1428.
            if (stream.Position <= chunkStartPosition)
            {
                break;
            }
        }

        if (waveFormat == null)
        {
            throw new FormatException("Invalid WAV file - No fmt chunk found");
        }
        if (dataChunkPosition == -1)
        {
            throw new FormatException("Invalid WAV file - No data chunk found");
        }
    }

    /// <summary>
    /// http://tech.ebu.ch/docs/tech/tech3306-2009.pdf
    /// </summary>
    private void ReadDs64Chunk(Stream stream)
    {
        int ds64ChunkId = ChunkIdentifier.ChunkIdentifierToInt32("ds64"u8);
        int chunkId = stream.ReadIntLittleEndian();
        if (chunkId != ds64ChunkId)
        {
            throw new FormatException("Invalid RF64 WAV file - No ds64 chunk found");
        }
        int chunkSize = stream.ReadIntLittleEndian();
        // The three 64-bit fields below occupy 24 bytes; anything smaller also hands the
        // ReadBytes at the end of this method a negative count.
        if (chunkSize < 24)
        {
            throw new FormatException($"Invalid RF64 WAV file - ds64 chunk size must be at least 24 bytes, but was {chunkSize}");
        }
        this.riffSize = stream.ReadLongLittleEndian();
        this.dataChunkLength = stream.ReadLongLittleEndian();
        /* long sampleCount */
        _ = stream.ReadLongLittleEndian(); // replaces the value in the fact chunk
        // The chunk-walking loop advances the stream by dataChunkLength, so a negative value
        // walks it backwards - at exactly -8 it doesn't move at all and spins forever. See #1428.
        if (riffSize < 0)
        {
            throw new FormatException($"Invalid RF64 WAV file - negative RIFF size ({riffSize}) in ds64 chunk");
        }
        if (dataChunkLength < 0)
        {
            throw new FormatException($"Invalid RF64 WAV file - negative data chunk length ({dataChunkLength}) in ds64 chunk");
        }
        // Get to the end of this chunk (should parse extra stuff later)
        long discardSize = chunkSize - 24L;
        if (stream.DiscardBytes(discardSize) != discardSize)
        {
            throw new InvalidDataException($"Could not discard {discardSize} bytes, because the stream probably ended prematurely.");
        }
    }

    private static RiffChunk GetRiffChunk(Stream stream, Int32 chunkIdentifier, Int32 chunkLength)
    {
        return new RiffChunk(chunkIdentifier, chunkLength, stream.Position);
    }

    private void ReadRiffHeader(Stream stream)
    {
        int header = stream.ReadIntLittleEndian();
        if (header == ChunkIdentifier.ChunkIdentifierToInt32("RF64"u8))
        {
            this.isRf64 = true;
        }
        else if (header != ChunkIdentifier.ChunkIdentifierToInt32("RIFF"u8))
        {
            throw new FormatException("Not a WAVE file - no RIFF header");
        }
    }

    /// <summary>
    /// WaveFormat
    /// </summary>
    public WaveFormat WaveFormat { get { return this.waveFormat; } }

    /// <summary>
    /// Data Chunk Position
    /// </summary>
    public long DataChunkPosition { get { return this.dataChunkPosition; } }

    /// <summary>
    /// Data Chunk Length
    /// </summary>
    public long DataChunkLength { get { return this.dataChunkLength; } }

    /// <summary>
    /// Riff Chunks
    /// </summary>
    public List<RiffChunk> RiffChunks { get { return this.riffChunks; } }
}
