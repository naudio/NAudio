
using System;
using System.IO;
using System.Text;
using System.Buffers;

namespace NAudio.Utils;

// Provides utilities to load and store strings of any text encoding into data streams.

internal partial class StreamUtilities
{
    /// <summary>
    /// Writes a string to the specified stream , under the specified encoding.
    /// </summary>
    /// <param name="stream">The stream to write the specified string.</param>
    /// <param name="value">The string to write.</param>
    /// <param name="encoding">The character encoding under which <paramref name="value"/> will be saved.</param>
    /// <param name="tempBufferSize">The buffer window to use, in bytes, for copying the converted string chunks to the stream.</param>
    /// <exception cref="ArgumentNullException"><paramref name="encoding"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tempBufferSize"/> is a negative value.</exception>
    /// <returns>The number of bytes written for saving the string into the data stream.</returns>
    public static long WriteString(this Stream stream, Encoding encoding, string value, int tempBufferSize = 1024)
    {
#if DEBUG
        ArgumentNullException.ThrowIfNull(encoding);
        ArgumentOutOfRangeException.ThrowIfNegative(tempBufferSize);
#endif
        if (string.IsNullOrEmpty(value)) { return 0L; }
        if (tempBufferSize < 1024) { tempBufferSize = 1024; }

        var encoder = encoding.GetEncoder();

        var buffer = ArrayPool<byte>.Shared.Rent(tempBufferSize);

        try
        {
            long totalBytes = 0L;
            bool encoderRunComplete;
            var stringSpan = value.AsSpan();

            do
            {
                encoder.Convert(stringSpan, buffer, stringSpan.Length <= 0, out int charsUsed, out int bytesUsed, out encoderRunComplete);

                if (bytesUsed > 0)
                {
                    // Why using the old byte[] overload is better:
                    // If the Stream implementation is pre-Span era, that means that the
                    // work is done directly with byte[] values, so it is already optimized
                    // as possible.
                    // On the other hand, if the Stream implementation is using the Span API,
                    // the usual implementation is just buffer.AsSpan(offset, count), so
                    // something that we would already do, and costs nothing.
                    //
                    // Instead, if we directly gave a span to Write,
                    // it could cost a pooled bridge on pre-Span implementations,
                    // so a buffer allocation + copy that offers nothing because
                    // we already have the managed buffer!
                    stream.Write(buffer, 0, bytesUsed);
                    totalBytes += bytesUsed;
                }

                stringSpan = stringSpan.Slice(charsUsed);

            } while (!encoderRunComplete);

            return totalBytes;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Reads a string value previously written with the <see cref="WriteString"/> method.
    /// </summary>
    /// <param name="stream">The data stream to read the specified string from.</param>
    /// <param name="encoding">The character encoding under which the string will be read back.</param>
    /// <param name="lengthInBytes">The number of bytes comprising the string data</param>
    /// <param name="tempBufferSize">Optional. The size of the buffer to use for copying the text chunks.</param>
    /// <returns>The read string.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="encoding"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lengthInBytes"/> is a negative value.</exception>
    public static string ReadString(this Stream stream, Encoding encoding, long lengthInBytes, int tempBufferSize = 1024)
    {
#if DEBUG
        ArgumentNullException.ThrowIfNull(encoding);
        ArgumentOutOfRangeException.ThrowIfNegative(lengthInBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(tempBufferSize);
#endif
        if (lengthInBytes == 0L) { return string.Empty; }
        if (tempBufferSize < 1024) { tempBufferSize = 1024; }

        if (lengthInBytes > tempBufferSize)
        {
            // The string's size is larger than a single processing buffer;
            // so, read the string in chunks of tempBufferSize and decode them.
            return ReadStringLarge(stream, encoding, lengthInBytes, tempBufferSize);
        }
        else
        {
            // Fast path: The string size in bytes is less or equal of a
            // single processing buffer, so we just rent a buffer
            // from the pool and then use that to decode the string.
            // Allocating a decoder and 2 processing buffers just
            // for a small string costs processing time.
            var buffer = ArrayPool<byte>.Shared.Rent(tempBufferSize);

            try
            {
                var bufferSpan = buffer.AsSpan(0, (int)lengthInBytes);
                FillBufferOrFail(stream, bufferSpan);
                return encoding.GetString(bufferSpan);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    // Workhorse method for reading large strings.
    // This method is used if we have a lot of bytes to decode.
    // Specifically, this is called when the lengthInBytes parameter is larger than the
    // temporary buffer size.
    // Note: We cannot know the final size, in characters, of the resulting string,
    // so we use a StringBuilder internally that holds all the decoded characters
    // by the decoding process, and are combined into a final string in the end.
    // While we cannot know the exact size of the string, we estimate it with GetMaxCharCount
    // before we begin the decoding process, so that to avoid as many StringBuilder resizes
    // as possible.
    private static string ReadStringLarge(Stream stream, Encoding encoding, long lengthInBytes, int tempBufferSize)
    {
        // Get the decoder now.
        // If this fails, at least we won't have initialized
        // the buffers, and nothing will have been allocated.
        Decoder decoder = encoding.GetDecoder();

        var byteBuffer = ArrayPool<byte>.Shared.Rent(tempBufferSize);

        try
        {
            // How many characters (at maximum) can the byte buffer give to us?
            // With that value we initialize our character buffer.
            var charBuffer = ArrayPool<char>.Shared.Rent(encoding.GetMaxCharCount(byteBuffer.Length));

            try
            {
                int chars = 0;
                // Estimate the number of characters of the string we are going to read.
                // This will avoid frequent resizes of the string builder.
                for (long remaining = lengthInBytes; remaining > 0L && chars >= 0; remaining -= int.MaxValue)
                {
                    chars += encoding.GetMaxCharCount((int)Math.Clamp(remaining, 0L, int.MaxValue));
                }
                // The estimated value has probably overflown, so cap it back to the maximum value.
                if (chars < 0) { chars = int.MaxValue; }

                bool decodingRunCompleted;
                Span<byte> byteBufferView;

                // Create the string builder.
                var builder = new StringBuilder(chars);

                while (lengthInBytes > 0L)
                {
                    // Compute the number of bytes to read from the stream.
                    byteBufferView = byteBuffer.AsSpan(0, (int)Math.Min(byteBuffer.Length, lengthInBytes));
                    // Read those bytes from the stream, and ensure that we have them.
                    FillBufferOrFail(stream, byteBufferView);

                    do
                    {
                        // Convert the data.
                        decoder.Convert(byteBufferView, charBuffer, false, out int bytesUsed, out int charsUsed, out decodingRunCompleted);

                        // Append the converted characters to the builder.
                        _ = builder.Append(charBuffer.AsSpan(0, charsUsed));

                        // Update the byte buffer view, and the remaining bytes.
                        byteBufferView = byteBufferView.Slice(bytesUsed);
                        lengthInBytes -= bytesUsed;
                    } while (!decodingRunCompleted);
                }

                // Now that we have consumed the bytes, we must call Convert with an empty byte span and flush=true
                // to ensure that any pending characters from the decoder have been stored to our string builder.

                do
                {
                    decoder.Convert([], charBuffer, true, out _, out int charsUsed, out decodingRunCompleted);

                    // Append the converted characters to the builder.
                    _ = builder.Append(charBuffer.AsSpan(0, charsUsed));
                } while (!decodingRunCompleted);

                return builder.ToString();
            }
            finally
            {
                ArrayPool<char>.Shared.Return(charBuffer);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(byteBuffer);
        }
    }
}
