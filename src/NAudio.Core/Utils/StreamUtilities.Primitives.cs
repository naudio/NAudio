
using System;
using System.IO;
using System.Buffers.Binary;

namespace NAudio.Utils;

internal partial class StreamUtilities
{
    #region Byte

    /// <summary>Reads a byte from the stream, or fails.</summary>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read byte value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static byte ReadByteOrFail(this Stream stream)
    {
        int v = stream.ReadByte();
        if (v == -1)
        {
            throw new EndOfStreamException("A byte could not be read from the stream.");
        }
        else
        {
            return unchecked((byte)v);
        }
    }

    /// <summary>Reads a signed byte from the stream, or fails.</summary>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed byte value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static sbyte ReadSByteOrFail(this Stream stream) => unchecked((sbyte)ReadByteOrFail(stream));

    #endregion

    #region Int16

    /// <summary>Reads a signed 16-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed 16-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static short ReadShortLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(short)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadInt16LittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes a signed 16-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteShortLittleEndian(this Stream stream, short value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(short)];
        BinaryPrimitives.WriteInt16LittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads a signed 16-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed 16-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static short ReadShortBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(short)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadInt16BigEndian(byteSpan);
    }

    /// <summary>
    /// Writes a signed 16-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteShortBigEndian(this Stream stream, short value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(short)];
        BinaryPrimitives.WriteInt16BigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region UInt16

    /// <summary>Reads an unsigned 16-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read unsigned 16-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static ushort ReadUShortLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ushort)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadUInt16LittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes an unsigned 16-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteUShortLittleEndian(this Stream stream, ushort value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads an unsigned 16-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read unsigned 16-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static ushort ReadUShortBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ushort)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadUInt16BigEndian(byteSpan);
    }

    /// <summary>
    /// Writes an unsigned 16-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteUShortBigEndian(this Stream stream, ushort value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16BigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region Int32

    /// <summary>Reads a signed 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed 32-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static int ReadIntLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(int)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadInt32LittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes a signed 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteIntLittleEndian(this Stream stream, int value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads a signed 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed 32-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static int ReadIntBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(int)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadInt32BigEndian(byteSpan);
    }

    /// <summary>
    /// Writes a signed 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteIntBigEndian(this Stream stream, int value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region UInt32

    /// <summary>Reads an unsigned 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read unsigned 32-bit value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static uint ReadUIntLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(uint)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadUInt32LittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes an unsigned 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteUIntLittleEndian(this Stream stream, uint value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads an unsigned 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read unsigned 32-bit value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static uint ReadUIntBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(uint)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadUInt32BigEndian(byteSpan);
    }

    /// <summary>
    /// Writes an unsigned 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteUIntBigEndian(this Stream stream, uint value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region Int64

    /// <summary>Reads a signed 64-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed 64-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static long ReadLongLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(long)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadInt64LittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes a signed 64-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteLongLittleEndian(this Stream stream, long value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads a signed 64-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read signed 64-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static long ReadLongBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(long)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadInt64BigEndian(byteSpan);
    }

    /// <summary>
    /// Writes a signed 64-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteLongBigEndian(this Stream stream, long value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region UInt64

    /// <summary>Reads an unsigned 64-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read unsigned 64-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static ulong ReadULongLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ulong)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadUInt64LittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes an unsigned 64-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteULongLittleEndian(this Stream stream, ulong value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads an unsigned 64-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read unsigned 64-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static ulong ReadULongBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ulong)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadUInt64BigEndian(byteSpan);
    }

    /// <summary>
    /// Writes an unsigned 64-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteULongBigEndian(this Stream stream, ulong value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64BigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region Single

    /// <summary>Reads a single-precision floating-point 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read single-precision floating-point 32-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static float ReadFloatLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(float)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadSingleLittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes a single-precision floating-point 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteFloatLittleEndian(this Stream stream, float value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(float)];
        BinaryPrimitives.WriteSingleLittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads a single-precision floating-point 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read single-precision floating-point 32-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static float ReadFloatBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(float)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadSingleBigEndian(byteSpan);
    }

    /// <summary>
    /// Writes a single-precision floating-point 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteFloatBigEndian(this Stream stream, float value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(float)];
        BinaryPrimitives.WriteSingleBigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion

    #region Double

    /// <summary>Reads a double-precision floating-point 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as little-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read double-precision floating-point 32-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static double ReadDoubleLittleEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(double)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadDoubleLittleEndian(byteSpan);
    }

    /// <summary>
    /// Writes a double-precision floating-point 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as little-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteDoubleLittleEndian(this Stream stream, double value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(double)];
        BinaryPrimitives.WriteDoubleLittleEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    /// <summary>Reads a double-precision floating-point 32-bit integer from the stream, or fails.</summary>
    /// <remarks>The integer is assumed to be stored as big-endian.</remarks>
    /// <param name="stream">The stream to read data from.</param>
    /// <returns>The read double-precision floating-point 32-bit integer value.</returns>
    /// <exception cref="EndOfStreamException">The stream has ended.</exception>
    public static double ReadDoubleBigEndian(this Stream stream)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(double)];
        FillBufferOrFail(stream, byteSpan);
        return BinaryPrimitives.ReadDoubleBigEndian(byteSpan);
    }

    /// <summary>
    /// Writes a double-precision floating-point 32-bit integer to the specified stream.
    /// </summary>
    /// <remarks>The integer is stored as big-endian.</remarks>
    /// <param name="stream">The stream to write data to.</param>
    /// <param name="value">The value to write.</param>
    public static void WriteDoubleBigEndian(this Stream stream, double value)
    {
        Span<byte> byteSpan = stackalloc byte[sizeof(double)];
        BinaryPrimitives.WriteDoubleBigEndian(byteSpan, value);
        stream.Write(byteSpan);
    }

    #endregion
}
