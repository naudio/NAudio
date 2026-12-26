
using System;
using System.IO;
using System.Buffers;
using System.Diagnostics;

namespace NAudio.Utils;

/// <summary>
/// Provides I/O utilities for all the file formats used by NAudio. <br />
/// Aims to replace the BinaryReader/Writer classes. <br />
/// This class is internal, and is only used by the Core library, and no one else. <br />
/// All of these utilities are testable; see the StreamUtilsTests class in the tests project.
/// </summary>
/// <remarks>
/// Most of these methods do not perform argument checks; that is the caller's job to
/// decide how the arguments are validated. The arguments are validated anyway in debug
/// mode to ensure that the tests of the readers/writers can catch any programming mistakes we do.
/// </remarks>
internal static partial class StreamUtilities
{
    // Attempts to entirely fill the buffer provided in the buffer,
    // doing repeated I/O calls if so required.
    // If the stream reaches it's end, the method throws an end-of-stream
    // exception.
    [DebuggerHidden]
    [StackTraceHidden]
    private static void FillBufferOrFail(Stream stream, Span<byte> buffer)
    {
        int read;
        while (buffer.Length > 0)
        {
            read = stream.Read(buffer);
            if (read == 0)
            {
                throw new EndOfStreamException("Unexpected end of stream occurred.");
            }
            else
            {
                buffer = buffer.Slice(read);
            }
        }
    }

    /// <summary>
    /// Attempts to fill the buffer span from this stream,
    /// reading repeatedly until the buffer is completely filled. <br />
    /// If the stream has reached it's end before the buffer has been
    /// completely filled, it throws <see cref="EndOfStreamException"/>.
    /// </summary>
    /// <remarks>
    /// This is equivalent to <see cref="Stream.ReadExactly(Span{byte})"/> but this is much more optimized.
    /// </remarks>
    /// <param name="stream">The stream to read data from and fill the buffer</param>
    /// <param name="buffer">The buffer to be completely filled with bytes read from <paramref name="stream"/>.</param>
    /// <exception cref="EndOfStreamException">The stream has ended before the buffer was completely filled.</exception>
    public static void FillSpanOrFail(this Stream stream, Span<byte> buffer) => FillBufferOrFail(stream, buffer);

    /// <summary>
    /// Copies all the bytes contained in this stream to the
    /// target stream provided to the parameter <paramref name="target"/>.
    /// </summary>
    /// <param name="stream">The stream to copy all the bytes that it contains.</param>
    /// <param name="target">The target stream to write all the bytes read from <paramref name="stream"/>.</param>
    /// <param name="bufferSize">The temporary buffer size to use for copying the data from this stream to <paramref name="target"/>.</param>
    /// <returns>Number of bytes copied from <paramref name="stream"/> to <paramref name="target"/>.</returns>
    public static long CopyAllToOtherStream(this Stream stream, Stream target, int bufferSize = 1024)
    {
#if DEBUG
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(bufferSize);
#endif
        int read;
        long transferred = 0L;

        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(bufferSize, 1024));

        try
        {
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                target.Write(buffer, 0, read);
                transferred += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return transferred;
    }

    /// <summary>
    /// Copies <paramref name="numberOfBytesToCopy"/> from this stream
    /// to the target stream provided to the parameter <paramref name="target"/>.
    /// </summary>
    /// <param name="stream">The stream to copy the bytes from.</param>
    /// <param name="target">The target stream to write the bytes read from <paramref name="stream"/>.</param>
    /// <param name="numberOfBytesToCopy">The number of bytes to copy to <paramref name="target"/>.</param>
    /// <param name="bufferSize">The temporary buffer size to use for copying the data from this stream to <paramref name="target"/>.</param>
    /// <returns>The number of bytes actually copied to the target stream; might be less than <paramref name="numberOfBytesToCopy"/> if the end of this stream is reached.</returns>
    public static long CopyBytesToOtherStream(this Stream stream, Stream target, long numberOfBytesToCopy, int bufferSize = 1024)
    {
#if DEBUG
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(bufferSize);
        ArgumentOutOfRangeException.ThrowIfNegative(numberOfBytesToCopy); // It is valid to pass 0.
#endif
        if (numberOfBytesToCopy <= 0L) { return 0L; }
        long transferred = numberOfBytesToCopy;

        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(bufferSize, 1024));

        try
        {
            int read;
            while (numberOfBytesToCopy > 0L && (read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, numberOfBytesToCopy))) > 0)
            {
                target.Write(buffer, 0, read);
                numberOfBytesToCopy -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return transferred - numberOfBytesToCopy;
    }

    /// <summary>
    /// Reads <paramref name="numberOfBytesToDiscard"/> bytes from this stream without storing them.
    /// </summary>
    /// <param name="stream">The stream to read and discard the specified bytes from.</param>
    /// <param name="numberOfBytesToDiscard">The number of bytes to discard from this <paramref name="stream"/>.</param>
    /// <param name="bufferSize">The temporary buffer size to use for discarding the data from this stream.</param>
    /// <returns>The number of bytes actually discarded from this stream; might be less than <paramref name="numberOfBytesToDiscard"/> if the end of this stream is reached.</returns>
    public static long DiscardBytes(this Stream stream, long numberOfBytesToDiscard, int bufferSize = 1024)
    {
#if DEBUG
        ArgumentOutOfRangeException.ThrowIfNegative(bufferSize);
        ArgumentOutOfRangeException.ThrowIfNegative(numberOfBytesToDiscard);
#endif
        if (numberOfBytesToDiscard <= 0L) { return 0L; }

        long discarded = numberOfBytesToDiscard;
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);

        try
        {
            int read;
            while (numberOfBytesToDiscard > 0L && (read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, numberOfBytesToDiscard))) > 0)
            {
                numberOfBytesToDiscard -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return discarded - numberOfBytesToDiscard;
    }

    /// <summary>
    /// Data alignment helper. <br />
    /// Can be used when needed to pad data in streams.
    /// </summary>
    /// <param name="align">The alignment, in bytes, to apply in the data. Must be multiples of 2</param>
    /// <param name="length">The length, in bytes, of the data where the alignment will be applied to.</param>
    /// <returns>The number of bytes to add in order to achieve the alignment specified by <paramref name="align"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="align"/> is not a number fully divisible by 2.</exception>
    public static int PadAlignment(int align, int length)
    {
        if ((align & 1) == 1)
        {
            throw new ArgumentOutOfRangeException(nameof(align), "The align parameter must always be a multiple of 2.");
        }
        else
        {
            int misalignment = length & (align - 1);
            return (misalignment == 0) ? 0 : align - misalignment;
        }
    }

    /// <summary>
    /// Data alignment helper. <br />
    /// Can be used when needed to pad data in streams.
    /// </summary>
    /// <param name="align">The alignment, in bytes, to apply in the data. Must be multiples of 2</param>
    /// <param name="length">The length, in bytes, of the data where the alignment will be applied to.</param>
    /// <returns>The number of bytes to add in order to achieve the alignment specified by <paramref name="align"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="align"/> is not a number fully divisible by 2.</exception>
    public static long PadAlignment(long align, long length)
    {
        if ((align & 1L) == 1L)
        {
            throw new ArgumentOutOfRangeException(nameof(align), "The align parameter must always be a multiple of 2.");
        }
        else
        {
            long misalignment = length & (align - 1L);
            return (misalignment == 0L) ? 0L : align - misalignment;
        }
    }
}
