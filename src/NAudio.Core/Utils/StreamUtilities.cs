using System;
using System.IO;
using System.Diagnostics;

namespace NAudio.Utils;

/// <summary>
/// Provides I/O utilities for all the file formats used by NAudio. <br />
/// Aims to replace the BinaryReader/Writer classes. <br />
/// This class is internal, and is only used by the Core library, and no one else. <br />
/// All of these utilities are testable; see the StreamUtilsTests class in the tests project.
/// </summary>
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

    // Attempts to fill the buffer span from the specified stream,
    // reading repeatedly until the buffer is completely filled. If
    // the stream has reached it's end, it throws.
    public static void FillSpanFromStream(Stream stream, Span<byte> buffer) => FillBufferOrFail(stream, buffer);
}
