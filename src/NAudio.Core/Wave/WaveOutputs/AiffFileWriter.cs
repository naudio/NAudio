
using System;
using System.IO;
using System.Buffers.Binary;

using NAudio.Utils;

namespace NAudio.Wave;

/// <summary>
/// This class writes audio data to a .aif file on disk
/// </summary>
/// <remarks>32 bit IEEE float audio is written as AIFF-C with the "fl32" compression type.</remarks>
public class AiffFileWriter : Stream
{
    private const uint AifcVersion1 = 0xA2805140; // the only version of AIFF-C
    private readonly Stream outStream;
    private long dataSizePos;
    private long commSampleCountPos;
    private long dataChunkSize; // audio bytes only, without the SSND offset and block size fields
    private readonly WaveFormat format;
    private readonly bool isFloat;
    private readonly string? filename;
    private readonly bool ownsStream;
    private bool streamDisposed = false;
    private byte[]? writeBuffer;

    /// <summary>
    /// Creates an Aiff file by reading all the data from a WaveProvider
    /// BEWARE: the WaveProvider MUST return 0 from its Read method when it is finished,
    /// or the Aiff File will grow indefinitely.
    /// </summary>
    /// <param name="filename">The filename to use</param>
    /// <param name="sourceProvider">The source WaveProvider</param>
    public static void CreateAiffFile(string filename, WaveStream sourceProvider)
    {
        using var writer = new AiffFileWriter(filename, sourceProvider.WaveFormat);
        byte[] buffer = new byte[16384];

        while (sourceProvider.Position < sourceProvider.Length)
        {
            int count = Math.Min((int)(sourceProvider.Length - sourceProvider.Position), buffer.Length);
            int bytesRead = sourceProvider.Read(buffer, 0, count);

            if (bytesRead == 0)
            {
                // end of source provider
                break;
            }

            writer.Write(buffer, 0, bytesRead);
        }
    }

    /// <summary>
    /// AiffFileWriter that actually writes to a stream
    /// </summary>
    /// <param name="outStream">Stream to be written to</param>
    /// <param name="format">Wave format to use</param>
    /// <remarks>
    /// The supplied stream is <b>not</b> owned by the writer: disposing the writer finalizes
    /// the AIFF header and flushes the stream, but leaves it open for the caller to dispose.
    /// Use the filename constructor if you want the writer to own and close the underlying file.
    /// </remarks>
    public AiffFileWriter(Stream outStream, WaveFormat format)
        : this(outStream, format, ownsStream: false)
    {
    }

    private AiffFileWriter(Stream outStream, WaveFormat format, bool ownsStream)
    {
        this.outStream = outStream;
        this.ownsStream = ownsStream;
        this.format = format;
        outStream.Write("FORM"u8);
        outStream.WriteIntBigEndian(0); // Placeholder.
        outStream.Write("AIFF"u8);
        // Plain AIFF can only hold integer samples, so floating point ones need AIFF-C
        // (AsStandardWaveFormat resolves the SubFormat of an extensible format)
        isFloat = format.BitsPerSample == 32 && format.AsStandardWaveFormat().Encoding == WaveFormatEncoding.IeeeFloat;
        outStream.Write(isFloat ? "AIFC"u8 : "AIFF"u8);
        if (isFloat)
        {
            outStream.Write("FVER"u8);
            outStream.WriteIntBigEndian(4);
            outStream.WriteUIntBigEndian(AifcVersion1);
        }

        CreateCommChunk();
        WriteSsndChunkHeader();
    }

    /// <summary>
    /// Creates a new AiffFileWriter
    /// </summary>
    /// <param name="filename">The filename to write to</param>
    /// <param name="format">The Wave Format of the output data</param>
    public AiffFileWriter(string filename, WaveFormat format)
        : this(new FileStream(filename, FileMode.Create, FileAccess.Write, FileShare.Read), format, ownsStream: true)
    {
        this.filename = filename;
    }

    private void WriteSsndChunkHeader()
    {
        outStream.Write("SSND"u8);
        dataSizePos = outStream.Position;
        outStream.WriteIntBigEndian(0);  // placeholder
        outStream.WriteIntBigEndian(0);  // zero offset
        outStream.WriteIntBigEndian(format.BlockAlign);
    }

    private void CreateCommChunk()
    {
        outStream.Write("COMM"u8);
        outStream.WriteIntBigEndian(isFloat ? 24 : 18);
        outStream.WriteShortBigEndian((short)format.Channels);
        commSampleCountPos = outStream.Position;
        outStream.WriteIntBigEndian(0);  // placeholder for total number of samples
        outStream.WriteShortBigEndian((short)format.BitsPerSample);
        outStream.Write(IEEE.ConvertToIeeeExtended(format.SampleRate));
        if (isFloat)
        {
            outStream.Write("fl32"u8);
            outStream.WriteShortBigEndian(0); // empty compression name, padded to an even length
        }
    }

    /// <summary>
    /// The aiff file name or null if not applicable
    /// </summary>
    [Obsolete("Use the FileName property instead.", false)]
    public string? Filename => filename;

    /// <summary>
    /// The name/path to the AIFF file that was opened or null if not applicable
    /// </summary>
    public string? FileName => filename;

    /// <summary>
    /// Number of bytes of audio in the data chunk
    /// </summary>
    public override long Length => dataChunkSize;

    /// <summary>
    /// WaveFormat of this aiff file
    /// </summary>
    public WaveFormat WaveFormat => format;

    /// <summary>
    /// Returns false: Cannot read from a AiffFileWriter
    /// </summary>
    public override bool CanRead => false;

    /// <summary>
    /// Returns true: Can write to a AiffFileWriter
    /// </summary>
    public override bool CanWrite => true;

    /// <summary>
    /// Returns false: Cannot seek within a AiffFileWriter
    /// </summary>
    public override bool CanSeek => false;

    /// <summary>
    /// Read is not supported for a AiffFileWriter
    /// </summary>
    public override int Read(byte[] buffer, int offset, int count)
        => throw new InvalidOperationException("Cannot read from an AiffFileWriter");

    /// <summary>
    /// Seek is not supported for a AiffFileWriter
    /// </summary>
    public override long Seek(long offset, SeekOrigin origin)
        => throw new InvalidOperationException("Cannot seek within an AiffFileWriter");

    /// <summary>
    /// SetLength is not supported for AiffFileWriter
    /// </summary>
    /// <param name="value"></param>
    public override void SetLength(long value)
        => throw new InvalidOperationException("Cannot set length of an AiffFileWriter");

    /// <summary>
    /// Gets the Position in the AiffFile (i.e. number of bytes written so far)
    /// </summary>
    public override long Position
    {
        get => dataChunkSize;
        set => throw new InvalidOperationException("Repositioning an AiffFileWriter is not supported");
    }

    /// <summary>
    /// Appends bytes to the AiffFile (assumes they are already in the correct format)
    /// </summary>
    /// <param name="data">the buffer containing the wave data</param>
    /// <param name="offset">the offset from which to start writing</param>
    /// <param name="count">the number of bytes to write</param>
    public override void Write(byte[] data, int offset, int count)
        => Write(data.AsSpan(offset, count));

    /// <summary>
    /// Appends bytes to the AiffFile (assumes they are already in the correct format)
    /// </summary>
    /// <param name="buffer">the buffer containing the wave data</param>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        // Reused across calls so writing doesn't allocate once the buffer is big enough
        writeBuffer = BufferHelpers.Ensure(writeBuffer, buffer.Length);
        Span<byte> modified = writeBuffer.AsSpan(0, buffer.Length);

        int bytesPerSample = format.BitsPerSample / 8;
        if (bytesPerSample <= 1)
        {
            // AIFF 8-bit PCM is signed two's-complement, but the incoming bytes are unsigned
            // (WAV-style, like every other path through Write, which converts WAV layout to
            // AIFF layout). Flip the sign bit on the way out so the file is valid signed AIFF.
            // Copy into a scratch buffer so the caller's array is not mutated. See issue #1178.
            for (int i = 0; i < buffer.Length; i++)
            {
                modified[i] = (byte)(buffer[i] ^ 0x80);
            }
        }
        else
        {
            buffer.CopyTo(modified);

            int completeSampleBytes = buffer.Length - (buffer.Length % bytesPerSample);
            for (int sampleStart = 0; sampleStart < completeSampleBytes; sampleStart += bytesPerSample)
            {
                modified.Slice(sampleStart, bytesPerSample).Reverse();
            }
        }

        outStream.Write(modified);
        dataChunkSize += buffer.Length;
    }

    /// <summary>
    /// Writes a single sample to the AIFF file.
    /// </summary>
    /// <param name="sample">The sample value, between -1.0f and 1.0f.</param>
    public void WriteSample(float sample)
    {
        if (WaveFormat.BitsPerSample == 16)
        {
            outStream.WriteShortBigEndian((short)(short.MaxValue * sample));
            dataChunkSize += 2;
        }
        else if (WaveFormat.BitsPerSample == 24)
        {
            AudioUtils.Write24BitPcmSampleBigEndian(outStream, AudioUtils.ConvertFloatTo24BitPcm(sample));
            dataChunkSize += 3;
        }
        else if (isFloat)
        {
            outStream.WriteFloatBigEndian(sample);
            dataChunkSize += 4;
        }
        else if (WaveFormat.BitsPerSample == 32 && WaveFormat.Encoding == WaveFormatEncoding.Extensible)
        {
            outStream.WriteIntBigEndian(AudioUtils.ConvertFloatTo32BitPcm(sample));
            dataChunkSize += 4;
        }
        else if (WaveFormat.BitsPerSample == 32 && WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat)
        {
            outStream.WriteFloatBigEndian(sample);
            dataChunkSize += 4;
        }
        else
        {
            throw new InvalidOperationException("Only 16, 24 or 32 bit PCM or IEEE float audio data supported");
        }
    }

    /// <summary>
    /// Writes 32 bit floating point samples to the Aiff file
    /// They will be converted to the appropriate bit depth depending on the WaveFormat of the AIF file
    /// </summary>
    /// <param name="samples">The buffer containing the floating point samples</param>
    /// <param name="offset">The offset from which to start writing</param>
    /// <param name="count">The number of floating point samples to write</param>
    public void WriteSamples(float[] samples, int offset, int count)
    {
        for (int n = 0; n < count; n++)
        {
            WriteSample(samples[offset + n]);
        }
    }

    /// <summary>
    /// Writes 16 bit samples to the Aiff file
    /// </summary>
    /// <param name="samples">The buffer containing the 16 bit samples</param>
    /// <param name="offset">The offset from which to start writing</param>
    /// <param name="count">The number of 16 bit samples to write</param>
    public void WriteSamples(short[] samples, int offset, int count)
        => WriteSamples(samples.AsSpan(offset, count));

    /// <summary>
    /// Writes 16 bit samples to the Aiff file
    /// </summary>
    /// <param name="samples">The buffer containing the 16 bit samples</param>
    public void WriteSamples(ReadOnlySpan<short> samples)
    {
        if (WaveFormat.BitsPerSample == 16) // 16 bit PCM data
        {
            for (int i = 0; i < samples.Length; i++)
            {
                outStream.WriteShortBigEndian(samples[i]);
            }
            dataChunkSize += samples.Length * 2;
        }
        else if (WaveFormat.BitsPerSample == 24) // 24 bit PCM data
        {
            Span<byte> value24 = stackalloc byte[3];
            for (int i = 0; i < samples.Length; i++)
            {
                int value = samples[i] << 8;
                value24[0] = (byte)((value >> 16) & 0xFF);
                value24[1] = (byte)((value >> 8) & 0xFF);
                value24[2] = (byte)(value & 0xFF);
                outStream.Write(value24);
            }
            dataChunkSize += samples.Length * 3;
        }
        else if (isFloat) // 32 bit IEEE float data
        {
            for (int i = 0; i < samples.Length; i++)
            {
                outStream.WriteFloatBigEndian(samples[i] / 32768f);
            }
            dataChunkSize += (samples.Length * 4);
        }
        else if (isFloat) // 32 bit IEEE float data
        {
            for (int i = 0; i < samples.Length; i++)
            {
                outStream.WriteFloatBigEndian(samples[i] / 32768f);
            }
            dataChunkSize += (samples.Length * 4);
        }
        else if (WaveFormat.BitsPerSample == 32 && WaveFormat.Encoding == WaveFormatEncoding.Extensible) // 32 bit PCM data
        {
            for (int i = 0; i < samples.Length; i++)
            {
                outStream.WriteIntBigEndian(samples[i] << 16);
            }
            dataChunkSize += samples.Length * 4;
        }
        else
        {
            throw new InvalidOperationException("Only 16, 24 or 32 bit PCM or IEEE float audio data supported");
        }
    }

    /// <summary>
    /// Ensures data is written to disk
    /// </summary>
    public override void Flush() => outStream.Flush();

    #region IDisposable Members

    /// <summary>
    /// Actually performs the close,making sure the header contains the correct data
    /// </summary>
    /// <param name="disposing">True if called from <see>Dispose</see></param>
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && (!streamDisposed))
            {
                try
                {
                    UpdateHeader(new BinaryWriter(outStream, System.Text.Encoding.UTF8, leaveOpen: true));
                }
                finally
                {
                    try
                    {
                        // in a finally block as we don't want the FileStream to run its disposer in
                        // the GC thread if the code above caused an IOException (e.g. due to disk full)
                        if (ownsStream)
                        {
                            // We opened the file (filename constructor), so we close it.
                            outStream.Dispose(); // will close the underlying base stream
                        }
                        else
                        {
                            // The caller handed us the stream; finalize the file by flushing,
                            // but leave the stream open for them to dispose.
                            outStream.Flush();
                        }
                    }
                    finally
                    {
                        // The older code did streamDisposed = true after the base stream 
                        // dispose call, but if that dispose call throws,
                        // the flag remains false, leaving the object into a bogus state.
                        // So we set it to true here to avoid that.
                        streamDisposed = true;
                    }
                }
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Updates the header with file size information
    /// </summary>
    protected virtual void UpdateHeader(BinaryWriter writer)
    {
        Flush();

        // Pad the SSND chunk to an even length. The pad byte is not counted in the chunk's own size,
        // but is part of the FORM size written below.
        if ((dataChunkSize & 1) == 1)
        {
            writer.Write((byte)0);
            writer.Flush();
        }

        writer.Seek(4, SeekOrigin.Begin);
        writer.Write(BinaryPrimitives.ReverseEndianness((int)(outStream.Length - 8)));
        UpdateCommChunk(writer);
        UpdateSsndChunk(writer);
    }

    private void UpdateCommChunk(BinaryWriter writer)
    {
        writer.Seek((int)commSampleCountPos, SeekOrigin.Begin);
        writer.Write(BinaryPrimitives.ReverseEndianness((int)(dataChunkSize * 8 / format.BitsPerSample / format.Channels)));
    }

    private void UpdateSsndChunk(BinaryWriter writer)
    {
        writer.Seek((int)dataSizePos, SeekOrigin.Begin);
        writer.Write(BinaryPrimitives.ReverseEndianness((int)(dataChunkSize + 8))); // plus the offset and block size fields
    }

    /// <summary>
    /// Finaliser - should only be called if the user forgot to close this AiffFileWriter
    /// </summary>
    ~AiffFileWriter()
    {
        System.Diagnostics.Debug.Fail("AiffFileWriter was not disposed");
        Dispose(false);
    }

    #endregion
}
