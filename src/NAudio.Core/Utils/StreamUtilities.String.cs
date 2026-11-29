
using System;
using System.IO;
using System.Text;
using System.Buffers;

namespace NAudio.Utils;

internal partial class StreamUtilities
{
    public static long WriteString(this Stream stream, Encoding encoding, string value, int tempBufferSize = 1024)
    {
        ArgumentNullException.ThrowIfNull(encoding);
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

                stringSpan = stringSpan.Slice(0, charsUsed);

            } while (!encoderRunComplete);

            return totalBytes;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static StringBuilder ReadString(this Stream stream, Encoding encoding, long lengthInBytes, int tempBufferSize = 1024)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        ArgumentOutOfRangeException.ThrowIfNegative(lengthInBytes);
        if (lengthInBytes == 0L) { return new(0); }
        if (tempBufferSize < 1024) { tempBufferSize = 1024; }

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
                    chars += encoding.GetMaxCharCount((int)Math.Clamp(remaining, 0, int.MaxValue));
                }
                // The estimated value has probably overflown, so cap it back to the maximum value.
                if (chars < 0) { chars = int.MaxValue; }

                bool decodingRunCompleted;
                Span<byte> byteBufferView;

                // Create the string builder.
                var builder = new StringBuilder(chars);

                while (lengthInBytes > 0L)
                {
                    // Compute the number of the bytes to read from the stream.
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
                        byteBufferView = byteBufferView.Slice(0, bytesUsed);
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

                return builder;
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
