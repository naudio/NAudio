
using System;
using System.IO;
using System.Runtime.CompilerServices;

using NAudio.Utils;

/// <summary>
/// Provides utility methods for audio processing and conversion.
/// </summary>
public static class AudioUtils
{
    /// <summary>
    /// Defines the maximum value of a 24-bit PCM sample. <br />
    /// Because there is no 24-bit data type, the values are stored as 32-bit integers, although only the first 24 bits of the integer are used.
    /// </summary>
    public const int Max24BitPcmSampleValue = 8388607;

    /// <summary>
    /// Defines the minimum value of a 24-bit PCM sample. <br />
    /// Because there is no 24-bit data type, the values are stored as 32-bit integers, although only the first 24 bits of the integer are used.
    /// </summary>
    public const int Min24BitPcmSampleValue = -8388608;

    /// <summary>
    /// Converts a 32-bit floating-point sample to 32-bit PCM.
    /// </summary>
    /// <remarks>
    /// The input sample is expected to be in the range of -1.0 to 1.0. <br />
    /// Values outside this range will be clamped to the maximum or minimum 32-bit PCM values.
    /// </remarks>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 32-bit PCM value.</returns>
    public static int ConvertFloatTo32BitPcm(float sample)
        => sample switch
        {
            >= 1.0f => int.MaxValue,
            <= -1.0f => int.MinValue,
            // The sample * 2147483647 calculation needs to be calculated with double-presicion
            // arithmentic; The single-precision arithmetic fails silently.
            _ => (int)(sample * 2147483647d)
        };

    /// <summary>
    /// Converts a 32-bit floating-point sample to 16-bit PCM.
    /// </summary>
    /// <remarks>
    /// The input sample is expected to be in the range of -1.0 to 1.0. <br />
    /// Values outside this range will be clamped to the maximum or minimum 16-bit PCM values.
    /// </remarks>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 16-bit PCM value.</returns>
    public static short ConvertFloatTo16BitPcm(float sample)
        => sample switch
        {
            >= 1.0f => short.MaxValue,
            <= -1.0f => short.MinValue,
            _ => (short)(sample * 32767f)
        };

    /// <summary>
    /// Converts a 32-bit floating-point sample to 24-bit PCM.
    /// </summary>
    /// <remarks>
    /// The input sample is expected to be in the range of -1.0 to 1.0. <br />
    /// Values outside this range will be clamped to the maximum or minimum 24-bit PCM values.
    /// </remarks>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 24-bit PCM value.</returns>
    public static int ConvertFloatTo24BitPcm(float sample)
        => sample switch
        {
            >= 1.0f => Max24BitPcmSampleValue,
            <= -1.0f => Min24BitPcmSampleValue,
            _ => (int)(sample * 8388607f)
        };

    /// <summary>
    /// Converts a 32-bit PCM sample to a 32-bit floating-point sample.
    /// </summary>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 32-bit floating-point value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ConvertPcm32BitTo32BitFloat(int sample) => sample / 2147483648f;

    /// <summary>
    /// Converts a 16-bit PCM sample to a 32-bit floating-point sample.
    /// </summary>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 32-bit floating-point value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ConvertPcm16BitTo32BitFloat(short sample) => sample / 32768f;

    /// <summary>
    /// Converts a 24-bit PCM sample to a 32-bit floating-point sample.
    /// </summary>
    /// <remarks>
    /// Although the input type is a 32-bit integer, only the 24 bits of it are used for the conversion.
    /// </remarks>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 32-bit floating-point value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ConvertPcm24BitTo32BitFloat(int sample) => sample / 8388608f;

    /// <summary>
    /// Converts a 16-bit PCM sample to a 24-bit PCM sample.
    /// </summary>
    /// <remarks>
    /// The input sample is expected to be in the range of -32768 to 32767. <br />
    /// Values outside this range will be clamped to the maximum or minimum 24-bit PCM values.
    /// </remarks>
    /// <param name="sample">The sample to convert.</param>
    /// <returns>The converted sample as a 24-bit PCM sample value.</returns>
    public static int ConvertPcm16BitTo24BitPcm(short sample)
        => sample switch
        {
            >= short.MaxValue => Max24BitPcmSampleValue,
            <= short.MinValue => Min24BitPcmSampleValue,
            _ => sample << 8
        };

    /// <summary>
    /// Writes a 24-bit PCM sample to the stream in big-endian format.
    /// </summary>
    /// <remarks>
    /// The method does <i>not</i> verify the input range of <paramref name="sample"/>;
    /// you are expected to validate it. 
    /// </remarks>
    /// <param name="stream">The stream to write to.</param>
    /// <param name="sample">The sample to write.</param>
    public static void Write24BitPcmSampleBigEndian(Stream stream, int sample)
    {
        Span<byte> bytes = stackalloc byte[4];
        Unsafe.WriteUnaligned(ref bytes[0], sample);

        if (BitConverter.IsLittleEndian) { bytes.Slice(0, 3).Reverse(); }

        stream.Write(bytes.Slice(BitConverter.IsLittleEndian ? 0 : 1, 3));
    }

    /// <summary>
    /// Reads a 24-bit PCM sample from the stream in big-endian format. <br />
    /// The value is returned as a 32-bit integer sample in the range of -8388608 to 8388607.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <returns>The read sample as a 32-bit integer value.</returns>
    public static int Read24BitPcmSampleBigEndian(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[4];
        bytes[3] = 0; // Initialize the last byte.
        stream.FillSpanOrFail(bytes.Slice(0, 3)); // Read the 3 bytes

        // Reverse the bytes if the CPU is little-endian to ensure correct interpretation of the 24-bit PCM sample.
        if (BitConverter.IsLittleEndian) { bytes.Reverse(); }
        // Sign-extend the result value by shifting 8 bits to the right.
        return Unsafe.ReadUnaligned<int>(ref bytes[0]) >> 8;
    }

    /// <summary>
    /// Writes a 24-bit PCM sample to the stream in little-endian format.
    /// </summary>
    /// <remarks>
    /// The method does <i>not</i> verify the input range of <paramref name="sample"/>;
    /// you are expected to validate it. 
    /// </remarks>
    /// <param name="stream">The stream to write to.</param>
    /// <param name="sample">The sample to write.</param>
    public static void Write24BitPcmSampleLittleEndian(Stream stream, int sample)
    {
        Span<byte> bytes = stackalloc byte[4];
        Unsafe.WriteUnaligned(ref bytes[0], sample);

        // Reverse the bytes if the CPU is big-endian to ensure correct interpretation of the 24-bit PCM sample.
        if (!BitConverter.IsLittleEndian) { bytes.Reverse(); }
        stream.Write(bytes.Slice(0, 3));
    }

    /// <summary>
    /// Reads a 24-bit PCM sample from the stream in little-endian format. <br />
    /// The value is returned as a 32-bit integer sample in the range of -8388608 to 8388607.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <returns>The read sample as a 32-bit integer value.</returns>
    public static int Read24BitPcmSampleLittleEndian(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = 0; // Initialize the first byte.
        stream.FillSpanOrFail(bytes.Slice(1, 3)); // Read the 3 bytes

        // Reverse the bytes if the CPU is big-endian to ensure correct interpretation of the 24-bit PCM sample.
        if (!BitConverter.IsLittleEndian) { bytes.Reverse(); }
        // Sign-extend the result value by shifting 8 bits to the right.
        return Unsafe.ReadUnaligned<int>(ref bytes[0]) >> 8;
    }
}