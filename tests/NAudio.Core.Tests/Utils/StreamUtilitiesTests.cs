
using System;
using System.IO;

using NAudio.Utils;

using NUnit.Framework;

namespace NAudio.Core.Tests.Utils;

#pragma warning disable CA1001 // Using MemoryStream as a field - created and disposed of by the test runner

/// <summary>
/// Runs verification checks on the <see cref="StreamUtilities"/> class;
/// checks whether primitive data are written and read correctly, under the
/// correct endianesses. For strings, it proves that the algorithm works and
/// correctly de/encodes the provided strings.
/// </summary>
[TestFixture]
public class StreamUtilitiesTests
{
    private MemoryStream stream;

    [OneTimeSetUp]
    public void Setup() => stream = new MemoryStream(1024); // 1 KB by default

    [OneTimeTearDown]
    public void Destroy()
    {
        stream.Dispose();
        stream = null;
    }

    // The workhorse method for verifying a pair of reading/writing methods:
    // accepts a value, the method for writing the value to the stream, and the 
    // method for reading the value from the stream.
    private T EncodeDecode<T>(T value, Action<Stream, T> writer, Func<Stream, T> reader)
    {
        stream.SetLength(0L); // Clean up the stream
        writer.Invoke(stream, value);
        stream.Position = 0L; // Reset position
        return reader.Invoke(stream);
    }

    [TestCase(0b01010101)]
    [TestCase(0b10101010)]
    [TestCase(byte.MaxValue)]
    public void VerifyByteOverload(byte value)
    {
        Assert.That(
            EncodeDecode(value, (s, v) => s.WriteByte(v), StreamUtilities.ReadByteOrFail),
            Is.EqualTo(value)
        );
    }

    [TestCase(0b01010101)]
    [TestCase(sbyte.MaxValue)]
    [TestCase(unchecked((sbyte)0b10101010))]
    public void VerifySByteOverload(sbyte value)
    {
        Assert.That(
            EncodeDecode(value, (s, v) => s.WriteByte(unchecked((byte)v)), StreamUtilities.ReadSByteOrFail),
            Is.EqualTo(value)
        );
    }

    [TestCase(short.MaxValue)]
    [TestCase(0b01010101_01010101)]
    [TestCase(0b01010101_10101010)]
    [TestCase(unchecked((short)0b10101010_01010101))]
    [TestCase(unchecked((short)0b10101010_10101010))]
    public void VerifyInt16Overloads(short value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteShortLittleEndian, StreamUtilities.ReadShortLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteShortBigEndian, StreamUtilities.ReadShortBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(ushort.MaxValue)]
    [TestCase(unchecked((ushort)0b01010101_01010101))]
    [TestCase(unchecked((ushort)0b01010101_10101010))]
    [TestCase(unchecked((ushort)0b10101010_01010101))]
    [TestCase(unchecked((ushort)0b10101010_10101010))]
    public void VerifyUInt16Overloads(ushort value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteUShortLittleEndian, StreamUtilities.ReadUShortLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteUShortBigEndian, StreamUtilities.ReadUShortBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(int.MaxValue)]
    [TestCase(0b01010101_01010101_01010101_01010101)]
    [TestCase(0b01010101_10101010_01010101_10101010)]
    [TestCase(unchecked((int)0b10101010_01010101_10101010_01010101))]
    [TestCase(unchecked((int)0b10101010_10101010_10101010_10101010))]
    public void VerifyInt32Overloads(int value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteIntLittleEndian, StreamUtilities.ReadIntLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteIntBigEndian, StreamUtilities.ReadIntBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(uint.MaxValue)]
    [TestCase(0b10101010_10101010_10101010_10101010)]
    [TestCase(0b10101010_01010101_10101010_01010101)]
    [TestCase(unchecked((uint)0b01010101_01010101_01010101_01010101))]
    [TestCase(unchecked((uint)0b01010101_10101010_01010101_10101010))]
    public void VerifyUInt32Overloads(uint value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteUIntLittleEndian, StreamUtilities.ReadUIntLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteUIntBigEndian, StreamUtilities.ReadUIntBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(long.MaxValue)]
    [TestCase(0b01010101_01010101_01010101_01010101_01010101_01010101_01010101_01010101)]
    [TestCase(0b01010101_10101010_01010101_10101010_01010101_10101010_01010101_10101010)]
    [TestCase(unchecked((long)0b10101010_01010101_10101010_01010101_10101010_01010101_10101010_01010101))]
    [TestCase(unchecked((long)0b10101010_10101010_10101010_10101010_10101010_10101010_10101010_10101010))]
    public void VerifyInt64Overloads(long value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteLongLittleEndian, StreamUtilities.ReadLongLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteLongBigEndian, StreamUtilities.ReadLongBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(ulong.MaxValue)]
    [TestCase(0b10101010_10101010_10101010_10101010_10101010_10101010_10101010_10101010)]
    [TestCase(0b10101010_01010101_10101010_01010101_10101010_01010101_10101010_01010101)]
    [TestCase(unchecked((ulong)0b01010101_10101010_01010101_10101010_01010101_10101010_01010101_10101010))]
    [TestCase(unchecked((ulong)0b01010101_01010101_01010101_01010101_01010101_01010101_01010101_01010101))]
    public void VerifyUInt64Overloads(ulong value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteULongLittleEndian, StreamUtilities.ReadULongLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteULongBigEndian, StreamUtilities.ReadULongBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(float.MaxValue)]
    [TestCase(unchecked((float)0b10101010_10101010_10101010_10101010))]
    [TestCase(unchecked((float)0b01010101_10101010_01010101_10101010))]
    [TestCase(unchecked((float)0b10101010_01010101_10101010_01010101))]
    [TestCase(unchecked((float)0b01010101_01010101_01010101_01010101))]
    public void VerifySingleOverloads(float value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteFloatLittleEndian, StreamUtilities.ReadFloatLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteFloatBigEndian, StreamUtilities.ReadFloatBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase(double.MaxValue)]
    [TestCase(unchecked((double)0b01010101_01010101_01010101_01010101_01010101_01010101_01010101_01010101))]
    [TestCase(unchecked((double)0b10101010_10101010_10101010_10101010_10101010_10101010_10101010_10101010))]
    [TestCase(unchecked((double)0b01010101_10101010_01010101_10101010_01010101_10101010_01010101_10101010))]
    [TestCase(unchecked((double)0b10101010_01010101_10101010_01010101_10101010_01010101_10101010_01010101))]
    public void VerifyDoubleOverloads(double value)
    {
        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteDoubleLittleEndian, StreamUtilities.ReadDoubleLittleEndian),
            Is.EqualTo(value),
            "Little-endian value could not be verified."
        );

        Assert.That(
            EncodeDecode(value, StreamUtilities.WriteDoubleBigEndian, StreamUtilities.ReadDoubleBigEndian),
            Is.EqualTo(value),
            "Big-endian value could not be verified."
        );
    }

    [TestCase("A string that has to be fit into a single buffer under simple encodings", 1024)]
    [TestCase("A VERY LARGE IN SIZE string that must be decoded into multiple buffers to test whether the large (in size) " +
        "string path is functioning as intended. Otherwise, this case will catch it for us. " +
        "If not, the string must have even more UTF-16 characters. " +
        "Here is some random text that tries to get this string to have enough characters to span into multiple buffers. " +
        "It does still not have too many characters? then this is bad, because we need it to have more characters, you know? " +
        "And maybe this is not even enough, we might need it to have more characters to test it. " +
        "So, here is more random text. " +
        "Oh, I should get more characters in here to join the large string party! " +
        "All the characters are dancing by now and I cannot control the length of the string, " +
        "so the string is probably going to explode, and if that explodes I explode with it too. " +
        "And if this is not a string to test our cases, then I am stupid for not making it longer. " +
        "So, in both cases I must be careful for the string to not explode but be large enough so " +
        "that the large string path can be tested. We cannot test it with less characters than the temporary buffer size. " +
        "Anyway, it should have enough characters by now. If this is still not enough, I am tired of writing and I should probably explode.", 2048)]
    public void VerifyStringEncodingDecoding(string str, int bufferSize)
    {
        long written;
        foreach (var encodingInfo in System.Text.Encoding.GetEncodings())
        {
            var encoding = encodingInfo.GetEncoding();
            stream.SetLength(0L);
            written = StreamUtilities.WriteString(stream, encoding, str, bufferSize);
            stream.Position = 0L;
            Assert.That(
                StreamUtilities.ReadString(stream, encoding, written, bufferSize),
                Is.EqualTo(str),
                $"Strings do not match!\nLength in bytes: {written}\nUsed encoding: {encodingInfo.Name}"
            );
        }
    }

    [Test]
    [Repeat(8)]
    public void VerifyFillSpanOrFail()
    {
        byte[] buffer = new byte[Random.Shared.Next(0, 1024)];
        Random.Shared.NextBytes(buffer);
        stream.SetLength(0L);
        stream.Write(buffer);
        stream.Position = 0L;
        var buffer2 = new byte[buffer.Length];
        StreamUtilities.FillSpanOrFail(stream, buffer2);
        Assert.That(
            buffer,
            Is.EquivalentTo(buffer),
            "Arrays do not match!"
        );
    }

    [Test]
    [Repeat(4)]
    public void VerifyCopyAllToOtherStream()
    {
        const int bufferSize = 512;
        stream.SetLength(0L);
        byte[] buffer = new byte[bufferSize];
        for (int I = Random.Shared.Next(4, 48); I > 0; I--)
        {
            Random.Shared.NextBytes(buffer);
            stream.Write(buffer);
        }
        var written = stream.Length;
        stream.Position = 0L;

        var stream2 = new MemoryStream((int)written);

        var copied = StreamUtilities.CopyAllToOtherStream(stream, stream2);

        Assert.That(
            written,
            Is.EqualTo(copied),
            "Copied bytes must match those that were written to the target stream!"
        );

        // Verify that both streams have the same contents
        stream.Position = stream2.Position = 0L;

        int read;
        var buffer2 = new byte[bufferSize];

        while ((read = stream2.Read(buffer2)) > 0)
        {
            StreamUtilities.FillSpanOrFail(stream, buffer.AsSpan(0, read));
            Assert.That(
                new ArraySegment<byte>(buffer, 0, read),
                Is.EquivalentTo(new ArraySegment<byte>(buffer2, 0, read)),
                "Buffer contents do not match!"
            );
        }
    }

    [Test]
    [Repeat(4)]
    public void VerifyCopyBytesToOtherStream()
    {
        const int bufferSize = 512;
        stream.SetLength(0L);
        byte[] buffer = new byte[bufferSize];
        for (int I = Random.Shared.Next(4, 48); I > 0; I--)
        {
            Random.Shared.NextBytes(buffer);
            stream.Write(buffer);
        }

        var written = stream.Length;
        stream.Position = 0L;

        var stream2 = new MemoryStream((int)written);

        var copied = StreamUtilities.CopyBytesToOtherStream(stream, stream2, written = Random.Shared.NextInt64(0L, written));

        Assert.That(
            written,
            Is.EqualTo(copied),
            "Copied bytes must match those that were written to the target stream!"
        );

        // Verify that both streams have the same contents
        stream.Position = stream2.Position = 0L;

        int read;
        var buffer2 = new byte[bufferSize];

        while ((read = stream2.Read(buffer2)) > 0)
        {
            StreamUtilities.FillSpanOrFail(stream, buffer.AsSpan(0, read));
            Assert.That(
                new ArraySegment<byte>(buffer, 0, read),
                Is.EquivalentTo(new ArraySegment<byte>(buffer2, 0, read)),
                "Buffer contents do not match!"
            );
        }
    }

    [Test]
    [Repeat(4)]
    public void VerifyDiscardBytes()
    {
        const int bufferSize = 512;
        stream.SetLength(0L);
        byte[] buffer = new byte[bufferSize];
        for (int I = Random.Shared.Next(4, 48); I > 0; I--)
        {
            Random.Shared.NextBytes(buffer);
            stream.Write(buffer);
        }

        stream.Position = 0L;
        long discardRun;
        long writtenBytes = stream.Length;

        while ((discardRun = Random.Shared.NextInt64(0L, writtenBytes)) > 0L)
        {
            long lastPos = stream.Position;

            Assert.That(
                StreamUtilities.DiscardBytes(stream, discardRun),
                Is.EqualTo(discardRun),
                $"Expected {discardRun} bytes to be discarded."
            );

            Assert.That(
                lastPos + discardRun,
                Is.EqualTo(stream.Position),
                "Expected the stream's position to be the same as the number of discarded bytes, but position values do not match."
            );

            writtenBytes -= discardRun;
        }
    }

    // The below tests verify whether the PadAlignment methods, given the 
    // alignment, length and expected padding bytes, return correct results.
    [TestCase(4, 4, 0)]
    [TestCase(8, 8, 0)]
    [TestCase(4, 6, 2)]
    [TestCase(8, 16, 0)]
    [TestCase(8, 10, 6)]
    [TestCase(16, 16, 0)]
    [TestCase(16, 14, 2)]
    [TestCase(16, 24, 8)]
    [TestCase(32, 53, 11)]
    public void PadAlignmentDoesReturnCorrectPaddingValue(int align, int length, int expectedPadding)
    {
        Assert.That(
            StreamUtilities.PadAlignment(align, length),
            Is.EqualTo(expectedPadding),
            "Expected padding in bytes does not match with what PadAlignment returned."
        );
    }

    [TestCase(4, 4, 0)]
    [TestCase(8, 8, 0)]
    [TestCase(4, 6, 2)]
    [TestCase(8, 16, 0)]
    [TestCase(8, 10, 6)]
    [TestCase(16, 16, 0)]
    [TestCase(16, 14, 2)]
    [TestCase(16, 24, 8)]
    [TestCase(32, 53, 11)]
    public void PadAlignmentDoesReturnCorrectPaddingValueLongOverload(long align, long length, long expectedPadding)
    {
        Assert.That(
            StreamUtilities.PadAlignment(align, length),
            Is.EqualTo(expectedPadding),
            "Expected padding in bytes does not match with what PadAlignment returned."
        );
    }

    // Verifies that odd alignment values are rejected by PadAlignment.
    [TestCase(1)]
    [TestCase(3)]
    [TestCase(7)]
    [TestCase(9)]
    [TestCase(11)]
    public void PadAlignmentDoesThrowOnInvalidAlignValue(int align)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StreamUtilities.PadAlignment(align, 68));
    }

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(7)]
    [TestCase(9)]
    [TestCase(11)]
    public void PadAlignmentDoesThrowOnInvalidAlignValueLongOverload(long align)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StreamUtilities.PadAlignment(align, 68L));
    }
}
