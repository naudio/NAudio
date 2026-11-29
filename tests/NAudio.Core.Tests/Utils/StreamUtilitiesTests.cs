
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
/// returns valid results.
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
}
